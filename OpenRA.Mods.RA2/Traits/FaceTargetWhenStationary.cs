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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("While the actor is standing still, turns its hull to face the target it last attacked, so the front armor takes the hits.")]
	public class FaceTargetWhenStationaryInfo : ConditionalTraitInfo, Requires<MobileInfo>, Requires<IFacingInfo>
	{
		[Desc("Ticks after the last attack for which the hull keeps facing the target (and its last known position).")]
		public readonly int HoldTicks = 150;

		[Desc("Offset from facing the target head on. Zero points the hull front straight at the target.")]
		public readonly WAngle FacingOffset = WAngle.Zero;

		[Desc("The hull only starts to turn once it is off by more than this. It then turns until it is exactly aligned.")]
		public readonly WAngle Tolerance = new WAngle(32);

		public override object Create(ActorInitializer init) { return new FaceTargetWhenStationary(this); }
	}

	public class FaceTargetWhenStationary : ConditionalTrait<FaceTargetWhenStationaryInfo>, INotifyAttack, ITick
	{
		Mobile mobile;
		IFacing facing;

		Target target = Target.Invalid;
		WPos lastPosition;
		int lastAttackTick = -1;
		bool turning;

		public FaceTargetWhenStationary(FaceTargetWhenStationaryInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			base.Created(self);
			mobile = self.Trait<Mobile>();
			facing = self.Trait<IFacing>();
		}

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			Record(self, target);
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel)
		{
			Record(self, target);
		}

		void Record(Actor self, in Target newTarget)
		{
			if (newTarget.Type == TargetType.Invalid)
				return;

			target = newTarget;
			lastPosition = newTarget.CenterPosition;
			lastAttackTick = self.World.WorldTick;
		}

		void ITick.Tick(Actor self)
		{
			if (lastAttackTick < 0)
				return;

			if (IsTraitDisabled || self.World.WorldTick - lastAttackTick > Info.HoldTicks)
			{
				lastAttackTick = -1;
				target = Target.Invalid;
				turning = false;
				return;
			}

			// Never fight a move or an explicit turn order (this includes the formation turn from MoveWithFacing).
			if (mobile.IsTraitDisabled || mobile.IsTraitPaused || mobile.CurrentMovementTypes != MovementType.None || self.CurrentActivity is Turn)
			{
				turning = false;
				return;
			}

			// Follow the target while it is a valid attack target, otherwise keep the last known position.
			if (target.Type != TargetType.Invalid && target.IsValidFor(self))
				lastPosition = target.CenterPosition;

			var delta = lastPosition - self.CenterPosition;
			if (delta.HorizontalLengthSquared == 0)
				return;

			var desired = delta.Yaw + Info.FacingOffset;
			var difference = (desired - facing.Facing).Angle;
			var offBy = Math.Min(difference, 1024 - difference);

			if (!turning && offBy <= Info.Tolerance.Angle)
				return;

			turning = true;
			facing.Facing = Util.TickFacing(facing.Facing, desired, facing.TurnSpeed);

			if (facing.Facing == desired)
				turning = false;
		}
	}
}
