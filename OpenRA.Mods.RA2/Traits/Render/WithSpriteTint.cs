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
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Multiplies the colours of this actor's sprites by a tint. Useful for matching the brightness of new full-colour art to older palette based art.")]
	public class WithSpriteTintInfo : ConditionalTraitInfo
	{
		[Desc("Colour multiplier (red, green, blue). 1 leaves the sprite unchanged, lower values darken it.")]
		public readonly float3 Tint = new float3(0.8f, 0.8f, 0.8f);

		[Desc("Only tint full-colour (PNG) sprites, leaving palette based (SHP) sprites alone.")]
		public readonly bool FullColorOnly = true;

		public override object Create(ActorInitializer init) { return new WithSpriteTint(this); }
	}

	public class WithSpriteTint : ConditionalTrait<WithSpriteTintInfo>, IRenderModifier
	{
		readonly WithSpriteTintInfo info;

		public WithSpriteTint(WithSpriteTintInfo info)
			: base(info)
		{
			this.info = info;
		}

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r)
		{
			if (IsTraitDisabled)
				return r;

			return r.Select(s =>
			{
				var sprite = s as SpriteRenderable;
				if (sprite == null || sprite.IsDecoration || (sprite.TintModifiers & TintModifiers.ReplaceColor) != 0)
					return s;

				if (info.FullColorOnly && !sprite.IsFullColor)
					return s;

				return (IRenderable)sprite.WithTint(sprite.Tint * info.Tint, sprite.TintModifiers);
			});
		}

		IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> bounds)
		{
			return bounds;
		}
	}
}
