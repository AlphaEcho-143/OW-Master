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

		[Desc("Extra distance beyond Range the target must get before the condition is revoked. Prevents flickering at the edge of the range.")]
		public readonly WDist ExitBuffer = new WDist(256);

		public override object Create(ActorInitializer init) { return new GrantConditionOnTargetRange(this); }
	}

	public class GrantConditionOnTargetRange : ConditionalTrait<GrantConditionOnTargetRangeInfo>, INotifyAttackTarget
	{
		int conditionToken = Actor.InvalidConditionToken;

		public GrantConditionOnTargetRange(GrantConditionOnTargetRangeInfo info)
			: base(info) { }

		void INotifyAttackTarget.AttackTargetUpdated(Actor self, in Target target)
		{
			if (IsTraitDisabled)
				return;

			var inRange = false;
			if (target.Type == TargetType.Actor)
			{
				var range = conditionToken != Actor.InvalidConditionToken ? Info.Range + Info.ExitBuffer : Info.Range;
				inRange = target.IsInRange(self.CenterPosition, range);
			}

			if (inRange && conditionToken == Actor.InvalidConditionToken)
				conditionToken = self.GrantCondition(Info.Condition);
			else if (!inRange && conditionToken != Actor.InvalidConditionToken)
				conditionToken = self.RevokeCondition(conditionToken);
		}

		protected override void TraitDisabled(Actor self)
		{
			if (conditionToken != Actor.InvalidConditionToken)
				conditionToken = self.RevokeCondition(conditionToken);
		}
	}
}
