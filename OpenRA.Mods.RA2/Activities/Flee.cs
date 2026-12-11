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
using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	/// <summary>
	/// Runs the actor back to the nearest friendly structure and holds it there.
	/// It deliberately ignores cancellation from new orders (so a panicked unit cannot be commanded),
	/// and only ends when the owning Morale trait calls End.
	/// </summary>
	public class Flee : Activity
	{
		const int RetryInterval = 25;

		readonly MoraleInfo info;
		readonly Mobile mobile;
		int retryCountdown;

		public Flee(Actor self, MoraleInfo info)
		{
			this.info = info;
			mobile = self.Trait<Mobile>();
			IsInterruptible = false;
		}

		/// <summary>Ends the flee and drops anything queued behind it, handing control back to the player.</summary>
		public void End(Actor self)
		{
			if (State == ActivityState.Done)
				return;

			IsInterruptible = true;
			Cancel(self);
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling || self.IsDead || !self.IsInWorld)
				return true;

			// Only runs while there is no child move, so this is also the "arrived or move failed" check.
			if (retryCountdown > 0)
			{
				retryCountdown--;
				return false;
			}

			retryCountdown = RetryInterval;

			var refuge = FindRefuge(self);
			if (refuge == null)
				return false;

			var range = info.RefugeArrivalRange;
			if ((refuge.CenterPosition - self.CenterPosition).HorizontalLengthSquared <= range.LengthSquared)
				return false;

			var cell = self.World.Map.CellContaining(refuge.CenterPosition);
			QueueChild(mobile.MoveTo(cell, Math.Max(1, range.Length / 1024), evaluateNearestMovableCell: true));
			return false;
		}

		Actor FindRefuge(Actor self)
		{
			Actor best = null;
			var bestDistance = long.MaxValue;

			foreach (var a in self.World.ActorsHavingTrait<Building>())
			{
				if (a.IsDead || !a.IsInWorld || !self.Owner.IsAlliedWith(a.Owner))
					continue;

				if (!info.RefugeTargetTypes.Overlaps(a.GetEnabledTargetTypes()))
					continue;

				var distance = (a.CenterPosition - self.CenterPosition).HorizontalLengthSquared;
				if (distance < bestDistance)
				{
					best = a;
					bestDistance = distance;
				}
			}

			return best;
		}
	}
}
