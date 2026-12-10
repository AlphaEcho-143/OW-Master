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

using System.Linq;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	/// <summary>
	/// The stock attack activity, plus a report of the current target to INotifyAttackTarget traits.
	/// </summary>
	public class AttackTracking : Attack
	{
		readonly INotifyAttackTarget[] listeners;

		public AttackTracking(Actor self, in Target target, bool allowMovement, bool forceAttack, Color? targetLineColor = null)
			: base(self, target, allowMovement, forceAttack, targetLineColor)
		{
			listeners = self.TraitsImplementing<INotifyAttackTarget>().ToArray();
		}

		public override bool Tick(Actor self)
		{
			var done = base.Tick(self);

			// Hidden or invalid targets are reported as Invalid rather than guessing where they are.
			var current = !done && target.IsValidFor(self) ? target : Target.Invalid;
			foreach (var listener in listeners)
				listener.AttackTargetUpdated(self, current, this);

			return done;
		}

		/// <summary>
		/// Cancels an in-progress chase move so the attack ranges are recalculated on the next tick,
		/// e.g. after a condition changed which armaments are active.
		/// </summary>
		public void CancelMove(Actor self)
		{
			ChildActivity?.Cancel(self);
		}

		protected override void OnLastRun(Actor self)
		{
			base.OnLastRun(self);

			foreach (var listener in listeners)
				listener.AttackTargetUpdated(self, Target.Invalid, this);
		}
	}
}
