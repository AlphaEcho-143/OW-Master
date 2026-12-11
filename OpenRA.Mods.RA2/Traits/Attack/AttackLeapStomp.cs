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

using System.Collections.Generic;
using OpenRA.Activities;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Like AttackLeap, but only leaps at targets that are far away, and only while LeapRequiresCondition is met. " +
		"Closer targets (or any target while the leap is not allowed) are attacked normally, using the armaments, without leaping. " +
		"The leap itself lands on the target and fires the armaments, so the landing damage comes from the actor's normal weapon.")]
	public class AttackLeapStompInfo : AttackLeapInfo
	{
		[Desc("Targets closer than this are never leapt at; the actor walks up and attacks normally.")]
		public readonly WDist LeapMinRange = WDist.FromCells(7);

		[Desc("The actor leaps once the target is within this range. Farther targets are approached first.")]
		public readonly WDist LeapMaxRange = WDist.FromCells(12);

		[ConsumedConditionReference]
		[Desc("Boolean expression that must be true for the actor to leap, e.g. `no-ore`. Leave empty to always allow leaping.")]
		public readonly BooleanExpression LeapRequiresCondition = null;

		[Desc("Ticks the actor stands and winds up before leaping. Set it to the windup animation's length: frames x frame time (ms) / 40.")]
		public readonly int WindupTicks = 6;

		[GrantedConditionReference]
		[Desc("Condition granted during the windup, so the windup sequence can be shown with a RequiresCondition body.")]
		public readonly string WindupCondition = "leap-windup";

		public override object Create(ActorInitializer init) { return new AttackLeapStomp(init.Self, this); }
	}

	public class AttackLeapStomp : AttackLeap
	{
		readonly AttackLeapStompInfo info;
		bool leapConditionMet;
		int windupToken = Actor.InvalidConditionToken;

		public AttackLeapStomp(Actor self, AttackLeapStompInfo info)
			: base(self, info)
		{
			this.info = info;
			leapConditionMet = info.LeapRequiresCondition == null;
		}

		public bool LeapAllowed => !IsTraitDisabled && leapConditionMet;

		public void GrantWindupCondition(Actor self)
		{
			if (windupToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(info.WindupCondition))
				windupToken = self.GrantCondition(info.WindupCondition);
		}

		public void RevokeWindupCondition(Actor self)
		{
			if (windupToken != Actor.InvalidConditionToken)
				windupToken = self.RevokeCondition(windupToken);
		}

		public override IEnumerable<VariableObserver> GetVariableObservers()
		{
			foreach (var observer in base.GetVariableObservers())
				yield return observer;

			if (info.LeapRequiresCondition != null)
				yield return new VariableObserver(LeapConditionChanged, info.LeapRequiresCondition.Variables);
		}

		void LeapConditionChanged(Actor self, IReadOnlyDictionary<string, int> conditions)
		{
			leapConditionMet = info.LeapRequiresCondition.Evaluate(conditions);
		}

		public Activity CreateStompActivity(Actor self, in Target target, bool allowMove, bool forceAttack, Color? targetLineColor)
		{
			return new OpenRA.Mods.Common.Activities.Attack(self, target, allowMove, forceAttack, targetLineColor);
		}

		public override Activity GetAttackActivity(Actor self, AttackSource source, in Target newTarget, bool allowMove, bool forceAttack, Color? targetLineColor)
		{
			if (LeapAllowed
				&& newTarget.Type == TargetType.Actor
				&& newTarget.Actor.TraitOrDefault<EdibleByLeap>() != null
				&& !newTarget.IsInRange(self.CenterPosition, info.LeapMinRange))
				return new LeapStompAttack(self, newTarget, allowMove, forceAttack, this, info, targetLineColor);

			return CreateStompActivity(self, newTarget, allowMove, forceAttack, targetLineColor);
		}
	}
}
