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
using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Cnc.Activities;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	/// <summary>
	/// Approaches the target to LeapMaxRange and leaps onto it, like the engine's LeapAttack, but with the leap range
	/// set by the trait instead of the armaments, and falling back to a normal attack when the target is too close
	/// or leaping is not allowed.
	/// </summary>
	public class LeapStompAttack : Activity, IActivityNotifyStanceChanged
	{
		readonly AttackLeapStomp attack;
		readonly AttackLeapStompInfo info;
		readonly Mobile mobile;
		readonly bool allowMovement;
		readonly bool forceAttack;
		readonly Color? targetLineColor;

		Target target;
		Target lastVisibleTarget;
		bool useLastVisibleTarget;
		Player lastVisibleOwner;
		BitSet<TargetableType> lastVisibleTargetTypes;
		bool stompQueued;
		int windupRemaining = -1;

		public LeapStompAttack(Actor self, in Target target, bool allowMovement, bool forceAttack,
			AttackLeapStomp attack, AttackLeapStompInfo info, Color? targetLineColor = null)
		{
			this.target = target;
			this.allowMovement = allowMovement;
			this.forceAttack = forceAttack;
			this.attack = attack;
			this.info = info;
			this.targetLineColor = targetLineColor;
			mobile = self.Trait<Mobile>();

			if ((target.Type == TargetType.Actor && target.Actor.CanBeViewedByPlayer(self.Owner))
				|| target.Type == TargetType.FrozenActor || target.Type == TargetType.Terrain)
			{
				lastVisibleTarget = Target.FromPos(target.CenterPosition);

				if (target.Type == TargetType.Actor)
				{
					lastVisibleOwner = target.Actor.Owner;
					lastVisibleTargetTypes = target.Actor.GetEnabledTargetTypes();
				}
				else if (target.Type == TargetType.FrozenActor)
				{
					lastVisibleOwner = target.FrozenActor.Owner;
					lastVisibleTargetTypes = target.FrozenActor.TargetTypes;
				}
			}
		}

		protected override void OnFirstRun(Actor self)
		{
			attack.IsAiming = true;
		}

		public override bool Tick(Actor self)
		{
			// Only runs while there is no child, so a queued stomp having finished means we are done.
			if (IsCanceling || stompQueued)
				return true;

			target = target.Recalculate(self.Owner, out var targetIsHiddenActor);
			if (!targetIsHiddenActor && target.Type == TargetType.Actor)
			{
				lastVisibleTarget = Target.FromTargetPositions(target);
				lastVisibleOwner = target.Actor.Owner;
				lastVisibleTargetTypes = target.Actor.GetEnabledTargetTypes();
			}

			useLastVisibleTarget = targetIsHiddenActor || !target.IsValidFor(self);

			if (useLastVisibleTarget && !lastVisibleTarget.IsValidFor(self))
				return true;

			var pos = self.CenterPosition;
			var checkTarget = useLastVisibleTarget ? lastVisibleTarget : target;

			// Too close to bother leaping (also covers a target that survived the landing), or leaping is not allowed.
			if (!attack.LeapAllowed || checkTarget.IsInRange(pos, info.LeapMinRange))
			{
				StopWindup(self);
				stompQueued = true;
				QueueChild(attack.CreateStompActivity(self, target, allowMovement, forceAttack, targetLineColor));
				return false;
			}

			if (!checkTarget.IsInRange(pos, info.LeapMaxRange))
			{
				StopWindup(self);

				if (!allowMovement)
					return true;

				QueueChild(mobile.MoveWithinRange(target, WDist.Zero, info.LeapMaxRange, checkTarget.CenterPosition, Color.Red));
				return false;
			}

			// Ready to leap, but the target isn't visible.
			if (targetIsHiddenActor || target.Type != TargetType.Actor)
				return true;

			if (!target.IsValidFor(self) || !attack.HasAnyValidWeapons(target))
				return true;

			var edible = target.Actor.TraitOrDefault<EdibleByLeap>();
			if (edible == null || !edible.CanLeap(self))
				return true;

			// Can't leap yet.
			if (attack.Armaments.All(a => a.IsReloading))
			{
				StopWindup(self);
				return false;
			}

			var targetMobile = target.Actor.TraitOrDefault<Mobile>();
			var targetSubcell = targetMobile != null ? targetMobile.ToSubCell : SubCell.Any;

			var destination = self.World.Map.CenterOfSubCell(target.Actor.Location, targetSubcell);
			var origin = self.World.Map.CenterOfSubCell(self.Location, mobile.FromSubCell);
			var desiredFacing = (destination - origin).Yaw;
			if (mobile.Facing != desiredFacing)
			{
				StopWindup(self);
				QueueChild(new Turn(self, desiredFacing));
				return false;
			}

			// Stand still and play the windup before taking off.
			if (windupRemaining < 0 && info.WindupTicks > 0)
			{
				windupRemaining = info.WindupTicks;
				attack.GrantWindupCondition(self);
			}

			if (windupRemaining > 0)
			{
				windupRemaining--;
				return false;
			}

			StopWindup(self);
			QueueChild(new Leap(target, mobile, targetMobile, info.Speed.Length, attack, edible));
			return false;
		}

		void StopWindup(Actor self)
		{
			windupRemaining = -1;
			attack.RevokeWindupCondition(self);
		}

		protected override void OnLastRun(Actor self)
		{
			StopWindup(self);
			attack.IsAiming = false;
		}

		protected override void OnActorDispose(Actor self)
		{
			attack.RevokeWindupCondition(self);
			base.OnActorDispose(self);
		}

		void IActivityNotifyStanceChanged.StanceChanged(Actor self, AutoTarget autoTarget, UnitStance oldStance, UnitStance newStance)
		{
			if (newStance > oldStance || forceAttack)
				return;

			if (!lastVisibleTarget.IsValidFor(self) || !autoTarget.HasValidTargetPriority(self, lastVisibleOwner, lastVisibleTargetTypes))
				target = Target.Invalid;
		}

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (targetLineColor != null)
				yield return new TargetLineNode(useLastVisibleTarget ? lastVisibleTarget : target, targetLineColor.Value);
		}
	}
}
