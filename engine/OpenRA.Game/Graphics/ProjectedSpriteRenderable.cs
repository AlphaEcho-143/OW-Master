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
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	// Draws a sprite warped onto the ground as a cheap shadow:
	// every point of the sprite is moved sideways in proportion to its height above the actor's ground point
	// ('shear') and its height is replaced by 'squash' times the original (negative values flip the sprite
	// below the ground point, towards the viewer).
	public class ProjectedSpriteRenderable : IRenderable, IFinalizedRenderable
	{
		readonly Sprite sprite;
		readonly WPos pos;
		readonly WVec offset;
		readonly PaletteReference palette;
		readonly float scale;
		readonly float alpha;
		readonly float3 tint;
		readonly TintModifiers tintModifiers;
		readonly float shear;
		readonly float squash;

		public ProjectedSpriteRenderable(Sprite sprite, WPos pos, WVec offset, int zOffset, PaletteReference palette, float scale,
			float alpha, float3 tint, TintModifiers tintModifiers, float shear, float squash)
		{
			this.sprite = sprite;
			this.pos = pos;
			this.offset = offset;
			ZOffset = zOffset;
			this.palette = palette;
			this.scale = scale;
			this.alpha = alpha;
			this.tint = tint;
			this.tintModifiers = tintModifiers;
			this.shear = shear;
			this.squash = squash;
		}

		public WPos Pos => pos + offset;
		public int ZOffset { get; }
		public bool IsDecoration => true;

		public IRenderable WithZOffset(int newOffset)
		{
			return new ProjectedSpriteRenderable(sprite, pos, offset, newOffset, palette, scale, alpha, tint, tintModifiers, shear, squash);
		}

		public IRenderable OffsetBy(in WVec vec)
		{
			return new ProjectedSpriteRenderable(sprite, pos + vec, offset, ZOffset, palette, scale, alpha, tint, tintModifiers, shear, squash);
		}

		public IRenderable AsDecoration() { return this; }

		public IFinalizedRenderable PrepareRender(WorldRenderer wr) { return this; }

		void Corners(WorldRenderer wr, out float3 a, out float3 b, out float3 c, out float3 d)
		{
			var anchor = wr.Screen3DPxPosition(pos) + wr.ScreenPxOffset(offset);
			var half = 0.5f * scale * sprite.Size;
			var size = scale * sprite.Size;
			var o = anchor - new float3((int)half.X, (int)half.Y, half.Z) + scale * sprite.Offset;

			a = Project(o, anchor.Y);
			b = Project(new float3(o.X + size.X, o.Y, o.Z), anchor.Y);
			c = Project(new float3(o.X + size.X, o.Y + size.Y, o.Z + size.Z), anchor.Y);
			d = Project(new float3(o.X, o.Y + size.Y, o.Z + size.Z), anchor.Y);
		}

		float3 Project(in float3 p, float groundY)
		{
			var height = groundY - p.Y;
			return new float3(p.X + shear * height, groundY - squash * height, p.Z);
		}

		public void Render(WorldRenderer wr)
		{
			var t = alpha * tint;
			if (wr.TerrainLighting != null && (tintModifiers & TintModifiers.IgnoreWorldTint) == 0)
				t *= wr.TerrainLighting.TintAt(pos);

			// Shader interprets negative alpha as a flag to use the tint colour directly instead of multiplying the sprite colour
			var a = alpha;
			if ((tintModifiers & TintModifiers.ReplaceColor) != 0)
				a *= -1;

			Corners(wr, out var ca, out var cb, out var cc, out var cd);
			Game.Renderer.WorldSpriteRenderer.DrawSprite(sprite, palette, ca, cb, cc, cd, t, a);
		}

		public void RenderDebugGeometry(WorldRenderer wr) { }

		public Rectangle ScreenBounds(WorldRenderer wr)
		{
			Corners(wr, out var a, out var b, out var c, out var d);
			var left = (int)Math.Floor(Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X)));
			var top = (int)Math.Floor(Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)));
			var right = (int)Math.Ceiling(Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)));
			var bottom = (int)Math.Ceiling(Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)));
			return new Rectangle(left, top, right - left, bottom - top);
		}
	}
}
