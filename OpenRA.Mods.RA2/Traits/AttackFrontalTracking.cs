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

using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Identical to AttackFrontal, but reports the actor's current attack target to INotifyAttackTarget traits (e.g. GrantConditionOnTargetRange). Use it instead of AttackFrontal, not alongside it.")]
	public class AttackFrontalTrackingInfo : AttackFrontalInfo
	{
		public override object Create(ActorInitializer init) { return new AttackFrontalTracking(init.Self, this); }
	}

	public class AttackFrontalTracking : AttackFrontal
	{
		public AttackFrontalTracking(Actor self, AttackFrontalTrackingInfo info)
			: base(self, info) { }

		public override Activity GetAttackActivity(Actor self, AttackSource source, in Target newTarget, bool allowMove, bool forceAttack, Color? targetLineColor = null)
		{
			return new AttackTracking(self, newTarget, allowMove, forceAttack, targetLineColor);
		}
	}
}
