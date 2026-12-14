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
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Makes the actor's sprite drift around while it exists, changing direction at random. " +
		"Only the picture moves: the actor stays on its cell, takes up no space and blocks nothing. " +
		"Meant for short lived smoke and dust actors.")]
	public class DriftVisualInfo : TraitInfo
	{
		[Desc("Horizontal drift per tick.")]
		public readonly WDist Speed = new(14);

		[Desc("Upward drift per tick.")]
		public readonly WDist Rise = new(10);

		[Desc("Ticks between direction changes.")]
		public readonly int TurnInterval = 5;

		public override object Create(ActorInitializer init) { return new DriftVisual(this); }
	}

	public class DriftVisual : ITick, IRenderModifier
	{
		readonly DriftVisualInfo info;

		WVec offset = WVec.Zero;
		WVec velocity = WVec.Zero;
		int ticks;

		public DriftVisual(DriftVisualInfo info)
		{
			this.info = info;
		}

		void ITick.Tick(Actor self)
		{
			if (ticks-- <= 0)
			{
				ticks = info.TurnInterval;

				// Purely cosmetic, so it uses the local random generator and can't desync.
				var angle = new WAngle(self.World.LocalRandom.Next(1024));
				velocity = new WVec(info.Speed, WDist.Zero, WDist.Zero).Rotate(WRot.FromYaw(angle));
			}

			offset += velocity + new WVec(0, 0, info.Rise.Length);
		}

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r)
		{
			var o = offset;
			return r.Select(a => a.OffsetBy(o));
		}

		IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> r)
		{
			return r;
		}
	}
}
