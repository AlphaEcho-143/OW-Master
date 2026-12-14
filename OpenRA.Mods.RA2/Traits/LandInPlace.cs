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

using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Lets an aircraft be ordered to land where it hovers, without picking a target cell. " +
		"Meant for the selection info panel's PanelAbility buttons. Any move order makes it take off again.")]
	public class LandInPlaceInfo : ConditionalTraitInfo, Requires<AircraftInfo>
	{
		[Desc("Order that makes the aircraft land on the cell it is over.")]
		public readonly string LandOrder = "LandInPlace";

		public override object Create(ActorInitializer init) { return new LandInPlace(this); }
	}

	public class LandInPlace : ConditionalTrait<LandInPlaceInfo>, IResolveOrder
	{
		public LandInPlace(LandInPlaceInfo info)
			: base(info) { }

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (IsTraitDisabled)
				return;

			if (order.OrderString == Info.LandOrder)
			{
				self.CancelActivity();
				self.QueueActivity(new Land(self, Target.FromCell(self.World, self.Location)));
			}
		}
	}
}
