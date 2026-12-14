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
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Draws a cheap shadow by warping (shearing and flattening) the actor's current sprite frame onto the ground.",
		"Only works for sprite based actors.")]
	public class WithProjectedShadowInfo : ConditionalTraitInfo
	{
		[Desc("Shadow colour and opacity (RRGGBBAA).")]
		public readonly Color ShadowColor = Color.FromArgb(110, 0, 0, 0);

		[Desc("Sideways displacement in pixels per pixel of height. Positive values cast the shadow to the right on screen.")]
		public readonly float Shear = 0.6f;

		[Desc("Vertical scale of the shadow. Negative values fold the shadow towards the viewer, positive values away from it.")]
		public readonly float Squash = -0.35f;

		[Desc("Shadow position offset relative to actor position (ground level).")]
		public readonly WVec Offset = WVec.Zero;

		[Desc("Shadow Z offset relative to actor sprite.")]
		public readonly int ZOffset = -5;

		public override object Create(ActorInitializer init) { return new WithProjectedShadow(this); }
	}

	public class WithProjectedShadow : ConditionalTrait<WithProjectedShadowInfo>, IRenderModifier
	{
		readonly WithProjectedShadowInfo info;
		readonly float3 shadowColor;
		readonly float shadowAlpha;

		public WithProjectedShadow(WithProjectedShadowInfo info)
			: base(info)
		{
			this.info = info;
			shadowColor = new float3(info.ShadowColor.R, info.ShadowColor.G, info.ShadowColor.B) / 255f;
			shadowAlpha = info.ShadowColor.A / 255f;
		}

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r)
		{
			if (IsTraitDisabled)
				return r;

			var height = self.World.Map.DistanceAboveTerrain(self.CenterPosition).Length;
			var positionOffset = info.Offset - new WVec(0, 0, height);
			var shadows = r.Where(s => !s.IsDecoration && s is SpriteRenderable)
				.Select(s => ((SpriteRenderable)s).AsProjectedShadow(positionOffset, s.ZOffset + height + info.ZOffset,
					shadowColor, shadowAlpha, info.Shear, info.Squash));

			return shadows.Concat(r);
		}

		IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> bounds)
		{
			foreach (var r in bounds)
				yield return r;

			if (IsTraitDisabled)
				yield break;

			var height = self.World.Map.DistanceAboveTerrain(self.CenterPosition).Length;
			var offset = wr.ScreenPxOffset(info.Offset - new WVec(0, 0, height));
			foreach (var r in bounds)
			{
				// A generous box around the warped sprite
				var extraWidth = (int)Math.Ceiling(Math.Abs(info.Shear) * r.Height);
				var extraHeight = (int)Math.Ceiling(Math.Abs(info.Squash) * r.Height);
				var x = info.Shear < 0 ? r.X - extraWidth : r.X;
				yield return new Rectangle(x + offset.X, r.Y + offset.Y, r.Width + extraWidth, r.Height + extraHeight);
			}
		}
	}
}
