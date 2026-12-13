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
	[Desc("Accepts the MoveFacing order: move to a cell, then turn the hull to a given facing. Issued by FormationInteractionController when the player drags with the move button.")]
	public class MoveWithFacingInfo : ConditionalTraitInfo, Requires<MobileInfo>
	{
		public const string OrderID = "MoveFacing";

		public override object Create(ActorInitializer init) { return new MoveWithFacing(this); }
	}

	public class MoveWithFacing : ConditionalTrait<MoveWithFacingInfo>, IResolveOrder, IOrderVoice
	{
		Mobile mobile;

		public MoveWithFacing(MoveWithFacingInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			base.Created(self);
			mobile = self.Trait<Mobile>();
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != MoveWithFacingInfo.OrderID || IsTraitDisabled || mobile.IsTraitDisabled)
				return;

			var map = self.World.Map;
			var cell = map.Clamp(map.CellContaining(order.Target.CenterPosition));
			if (!mobile.Info.LocomotorInfo.MoveIntoShroud && !self.Owner.Shroud.IsExplored(cell))
				return;

			var desiredFacing = new WAngle((int)order.ExtraData);

			// A new (unqueued) order cancels whatever was running, including a turn that is still in progress.
			self.QueueActivity(order.Queued, mobile.MoveTo(cell, 0, null, true, mobile.Info.TargetLineColor));
			self.QueueActivity(true, new Turn(self, desiredFacing));
			self.ShowTargetLines();
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			if (order.OrderString != MoveWithFacingInfo.OrderID || IsTraitDisabled || mobile.IsTraitDisabled)
				return null;

			return mobile.Info.Voice;
		}
	}
}
