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
	[Desc("Grants a condition while the harvester is actively harvesting. It starts when a load is harvested and ends " +
		"RevokeDelay ticks after the last one, or as soon as the harvester starts moving to resources or a refinery.")]
	public class GrantConditionOnHarvestingInfo : ConditionalTraitInfo, Requires<HarvesterInfo>
	{
		[FieldLoader.Require]
		[GrantedConditionReference]
		[Desc("The condition to grant while harvesting.")]
		public readonly string Condition = null;

		[Desc("Ticks without harvesting before the condition is removed. Should be a little more than the harvester's BaleLoadDelay.")]
		public readonly int RevokeDelay = 15;

		public override object Create(ActorInitializer init) { return new GrantConditionOnHarvesting(this); }
	}

	public class GrantConditionOnHarvesting : ConditionalTrait<GrantConditionOnHarvestingInfo>, INotifyHarvesterAction, ITick
	{
		int conditionToken = Actor.InvalidConditionToken;
		int remaining;

		public GrantConditionOnHarvesting(GrantConditionOnHarvestingInfo info)
			: base(info) { }

		void INotifyHarvesterAction.Harvested(Actor self, string resourceType)
		{
			if (IsTraitDisabled)
				return;

			remaining = Info.RevokeDelay;

			if (conditionToken == Actor.InvalidConditionToken)
				conditionToken = self.GrantCondition(Info.Condition);
		}

		void INotifyHarvesterAction.MovingToResources(Actor self, CPos targetCell) { Revoke(self); }
		void INotifyHarvesterAction.MovingToRefinery(Actor self, Actor refineryActor) { Revoke(self); }
		void INotifyHarvesterAction.MovementCancelled(Actor self) { Revoke(self); }

		void ITick.Tick(Actor self)
		{
			if (conditionToken != Actor.InvalidConditionToken && --remaining <= 0)
				Revoke(self);
		}

		protected override void TraitDisabled(Actor self)
		{
			Revoke(self);
		}

		void Revoke(Actor self)
		{
			if (conditionToken != Actor.InvalidConditionToken)
				conditionToken = self.RevokeCondition(conditionToken);
		}
	}
}
