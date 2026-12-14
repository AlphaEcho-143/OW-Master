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
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("While enabled, limits how far the actor reveals shroud to a fixed range, whatever its normal range is. " +
		"The engine's RevealsShroudMultiplier only scales by a percentage, so this works out the percentage per actor.")]
	public class RevealsShroudCapInfo : ConditionalTraitInfo
	{
		[Desc("The furthest the actor can see while this is enabled.")]
		public readonly WDist Range = WDist.FromCells(1);

		public override object Create(ActorInitializer init) { return new RevealsShroudCap(init.Self, this); }
	}

	public class RevealsShroudCap : ConditionalTrait<RevealsShroudCapInfo>, IRevealsShroudModifier
	{
		readonly int baseRange;

		public RevealsShroudCap(Actor self, RevealsShroudCapInfo info)
			: base(info)
		{
			var reveals = self.Info.TraitInfos<RevealsShroudInfo>().FirstOrDefault();
			baseRange = reveals?.Range.Length ?? 0;
		}

		int IRevealsShroudModifier.GetRevealsShroudModifier()
		{
			if (IsTraitDisabled || baseRange <= Info.Range.Length)
				return 100;

			return Math.Max(1, (Info.Range.Length * 100 + baseRange / 2) / baseRange);
		}
	}
}
