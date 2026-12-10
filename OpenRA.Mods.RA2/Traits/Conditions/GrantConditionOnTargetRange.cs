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

using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Grants a condition while the actor's own attack target is within a given range. Requires AttackFrontalTracking.")]
	public class GrantConditionOnTargetRangeInfo : ConditionalTraitInfo
	{
		[FieldLoader.Require]
		[GrantedConditionReference]
		[Desc("The condition to grant while the target is within range.")]
		public readonly string Condition = null;

		[Desc("Grant the condition while the current attack target is within this range. Set to your melee weapon's range.")]
		public readonly WDist Range = new WDist(1536);

		[Desc("Extra distance beyond Range the target must get before the condition starts to be removed. Prevents flickering at the edge of the range.")]
		public readonly WDist ExitBuffer = new WDist(256);

		[Desc("Ticks to keep the condition after the target has left Range + ExitBuffer (or the attack has ended). 0 removes it immediately.")]
		public readonly int LingerTicks = 0;

		public override object Create(ActorInitializer init) { return new GrantConditionOnTargetRange(this); }
	}

	public class GrantConditionOnTargetRange : ConditionalTrait<GrantConditionOnTargetRangeInfo>, INotifyAttackTarget, ITick
	{
		int conditionToken = Actor.InvalidConditionToken;
		int lingerRemaining;

		Target currentTarget = Target.Invalid;
		AttackTracking currentAttack;

		public GrantConditionOnTargetRange(GrantConditionOnTargetRangeInfo info)
			: base(info) { }

		// The attack activity only reports in while it is the one ticking, i.e. not while it is running a chase move.
		// So this just remembers the target; the range is re-checked every tick in Tick, which is not subject to that.
		void INotifyAttackTarget.AttackTargetUpdated(Actor self, in Target target, AttackTracking attack)
		{
			if (target.Type == TargetType.Invalid)
			{
				if (currentAttack == attack)
				{
					currentTarget = Target.Invalid;
					currentAttack = null;
				}

				return;
			}

			currentTarget = target;
			currentAttack = attack;
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled)
				return;

			var granted = conditionToken != Actor.InvalidConditionToken;
			if (!granted && currentTarget.Type == TargetType.Invalid)
				return;

			var inRange = false;
			if (currentTarget.Type == TargetType.Actor && currentTarget.IsValidFor(self))
			{
				// Hysteresis: it takes more distance to lose the condition than it did to gain it.
				var range = granted ? Info.Range + Info.ExitBuffer : Info.Range;
				inRange = currentTarget.IsInRange(self.CenterPosition, range);
			}

			if (inRange)
			{
				lingerRemaining = Info.LingerTicks;
				if (!granted)
					conditionToken = self.GrantCondition(Info.Condition);

				return;
			}

			if (!granted)
				return;

			if (lingerRemaining > 0)
			{
				lingerRemaining--;
				return;
			}

			conditionToken = self.RevokeCondition(conditionToken);

			// While the condition was active only the melee armament counted, so the attack activity may be mid-way
			// through a chase move sized for melee range. Stop it so ranges are recalculated with the armaments now active.
			currentAttack?.CancelMove(self);
		}

		protected override void TraitDisabled(Actor self)
		{
			if (conditionToken != Actor.InvalidConditionToken)
				conditionToken = self.RevokeCondition(conditionToken);

			lingerRemaining = 0;
		}
	}
}
