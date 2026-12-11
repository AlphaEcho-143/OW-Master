#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("A secondary 'morale' health pool. Drained by taking damage and by nearby ally deaths (see MoraleImpact), regenerates when not damaged. " +
		"At zero the actor is shaken (grants ShakenCondition) until it recovers, and while shaken may panic and flee to the nearest friendly structure.")]
	public class MoraleInfo : ConditionalTraitInfo
	{
		[Desc("Size of the morale pool.")]
		public readonly int MaxMorale = 100;

		[Desc("Morale lost each time the actor takes damage (any weapon).")]
		public readonly int DamageMorale = 10;

		[Desc("Ticks without taking damage before morale starts to regenerate.")]
		public readonly int RegenDelay = 125;

		[Desc("Ticks between regeneration steps.")]
		public readonly int RegenInterval = 10;

		[Desc("Morale restored per regeneration step.")]
		public readonly int RegenAmount = 1;

		[ConsumedConditionReference]
		[Desc("While this condition is active the actor regenerates faster and cannot start fleeing. An active panic is ended immediately. " +
			"Grant it with ProximityExternalCondition from officer units (the actor needs a matching ExternalCondition).")]
		public readonly string RalliedCondition = "morale-rallied";

		[Desc("Regeneration speed as a percentage of normal while rallied.")]
		public readonly int RalliedRegenPercent = 300;

		[GrantedConditionReference]
		[Desc("Condition granted while morale is depleted (until it recovers to RecoverThreshold).")]
		public readonly string ShakenCondition = "morale-shaken";

		[Desc("Morale (absolute value) the actor must regenerate to before it stops being shaken.")]
		public readonly int RecoverThreshold = 30;

		[GrantedConditionReference]
		[Desc("Condition granted while the actor is panicking and fleeing.")]
		public readonly string PanickedCondition = "morale-panicked";

		[Desc("Chance (out of 100) per check that a shaken actor starts to panic.")]
		public readonly int PanicChance = 25;

		[Desc("Ticks between panic checks while shaken.")]
		public readonly int PanicCheckInterval = 25;

		[Desc("Target types of the structures a panicked actor runs to. The nearest allied one is used.")]
		public readonly BitSet<TargetableType> RefugeTargetTypes = new BitSet<TargetableType>("Structure");

		[Desc("A fleeing actor holds still once it is within this distance of the structure's center.")]
		public readonly WDist RefugeArrivalRange = WDist.FromCells(6);

		[Desc("Color of the morale bar shown when the actor is selected.")]
		public readonly Color BarColor = Color.FromArgb(255, 70, 140, 255);

		public override object Create(ActorInitializer init) { return new Morale(init.Self, this); }
	}

	public class Morale : ConditionalTrait<MoraleInfo>, ITick, INotifyDamage, ISelectionBar
	{
		readonly Actor self;

		[Sync]
		int morale;

		[Sync]
		int ticksSinceDamage;

		[Sync]
		int regenProgress;

		[Sync]
		int panicCheckCountdown;

		[Sync]
		bool rallied;

		int shakenToken = Actor.InvalidConditionToken;
		int panickedToken = Actor.InvalidConditionToken;
		Flee flee;

		public Morale(Actor self, MoraleInfo info)
			: base(info)
		{
			this.self = self;
			morale = info.MaxMorale;
			ticksSinceDamage = info.RegenDelay;
			panicCheckCountdown = info.PanicCheckInterval;
		}

		public int CurrentMorale => morale;
		public bool IsShaken => shakenToken != Actor.InvalidConditionToken;
		public bool IsPanicked => panickedToken != Actor.InvalidConditionToken;

		public override IEnumerable<VariableObserver> GetVariableObservers()
		{
			foreach (var observer in base.GetVariableObservers())
				yield return observer;

			if (!string.IsNullOrEmpty(Info.RalliedCondition))
				yield return new VariableObserver(RalliedChanged, new[] { Info.RalliedCondition });
		}

		void RalliedChanged(Actor self, IReadOnlyDictionary<string, int> conditions)
		{
			rallied = conditions.TryGetValue(Info.RalliedCondition, out var count) && count > 0;

			// A new officer arriving breaks the panic and hands control back.
			if (rallied)
				EndPanic();
		}

		protected override void TraitEnabled(Actor self)
		{
			morale = Info.MaxMorale;
			ticksSinceDamage = Info.RegenDelay;
			regenProgress = 0;
			panicCheckCountdown = Info.PanicCheckInterval;
		}

		protected override void TraitDisabled(Actor self)
		{
			EndPanic();

			if (IsShaken)
				shakenToken = self.RevokeCondition(shakenToken);
		}

		/// <summary>Called by MoraleImpact when a nearby unit dies.</summary>
		public void ReduceMorale(int amount)
		{
			if (IsTraitDisabled || amount <= 0)
				return;

			SetMorale(morale - amount);
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (IsTraitDisabled || e.Damage.Value <= 0)
				return;

			ticksSinceDamage = 0;
			regenProgress = 0;
			SetMorale(morale - Info.DamageMorale);
		}

		void SetMorale(int value)
		{
			morale = Math.Clamp(value, 0, Info.MaxMorale);

			if (morale <= 0 && !IsShaken)
				shakenToken = self.GrantCondition(Info.ShakenCondition);
			else if (IsShaken && morale >= Info.RecoverThreshold)
			{
				shakenToken = self.RevokeCondition(shakenToken);
				EndPanic();
			}
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled)
				return;

			if (ticksSinceDamage < Info.RegenDelay)
				ticksSinceDamage++;
			else if (morale < Info.MaxMorale)
			{
				regenProgress += rallied ? Info.RalliedRegenPercent : 100;

				var stepCost = Math.Max(1, Info.RegenInterval) * 100;
				if (regenProgress >= stepCost)
				{
					var steps = regenProgress / stepCost;
					regenProgress -= steps * stepCost;
					SetMorale(morale + steps * Info.RegenAmount);
				}
			}

			if (IsShaken && !IsPanicked && !rallied && self.IsInWorld && --panicCheckCountdown <= 0)
			{
				panicCheckCountdown = Info.PanicCheckInterval;
				if (self.World.SharedRandom.Next(100) < Info.PanicChance)
					StartPanic();
			}
		}

		void StartPanic()
		{
			if (IsPanicked || self.TraitOrDefault<Mobile>() == null)
				return;

			panickedToken = self.GrantCondition(Info.PanickedCondition);
			flee = new Flee(self, Info);
			self.CancelActivity();
			self.QueueActivity(flee);
		}

		void EndPanic()
		{
			if (!IsPanicked)
				return;

			panickedToken = self.RevokeCondition(panickedToken);

			if (flee != null)
			{
				flee.End(self);
				flee = null;
			}
		}

		bool ShowBar => !IsTraitDisabled && self.Owner.IsAlliedWith(self.World.RenderPlayer);

		float ISelectionBar.GetValue()
		{
			return ShowBar ? morale / (float)Info.MaxMorale : 0;
		}

		Color ISelectionBar.GetColor() { return Info.BarColor; }
		bool ISelectionBar.DisplayWhenEmpty => ShowBar;
	}
}
