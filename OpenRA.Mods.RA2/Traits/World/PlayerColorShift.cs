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
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	[Desc("Creates a palette per player that recolours full-colour (PNG) sprites.",
		"Pixels painted in the reference hue (red by default) are shifted to the player colour in the sprite shader.",
		"The palette is a copy of the player's normal remapped palette, so indexed (SHP) sprites that use it still look correct.",
		"Add this to the World actor definition after PlayerColorPalette.")]
	public class PlayerColorShiftInfo : TraitInfo
	{
		[PaletteReference(true)]
		[Desc("Prefix of the existing per-player palettes to copy.")]
		public readonly string BasePalette = "player";

		[PaletteDefinition(true)]
		[Desc("The prefix for the resulting player palettes. Use it as RenderSprites: PlayerPalette.")]
		public readonly string BaseName = "playershift";

		[Desc("Hue (0 to 1, as the shader sees it) of the paint that marks the player colour area. 0 is red.")]
		public readonly float ReferenceHue = 0f;

		[Desc("Pixels within this hue distance of the reference hue are recoloured. Hues wrap around, so red paint on either side of 0 is matched.",
			"Keep it small enough to leave out neighbouring colours: skin tones start at about 0.03 in the shader's hue scale.")]
		public readonly float HueTolerance = 0.01f;

		[Desc("Allow palette modifiers to change the palette.")]
		public readonly bool AllowModifiers = true;

		public override object Create(ActorInitializer init) { return new PlayerColorShift(this); }
	}

	public class PlayerColorShift : ILoadsPlayerPalettes
	{
		readonly PlayerColorShiftInfo info;

		public PlayerColorShift(PlayerColorShiftInfo info)
		{
			this.info = info;
		}

		// The shader works on linear colours, so compute the target hue, saturation and value the same way.
		static float ToLinear(byte value)
		{
			var c = value / 255f;
			return c <= 0.04045f ? c / 12.92f : (float)Math.Pow((c + 0.055f) / 1.055f, 2.4f);
		}

		public void LoadPlayerPalettes(WorldRenderer wr, string playerName, Color color, bool replaceExisting)
		{
			var name = info.BaseName + playerName;
			var pal = new ImmutablePalette(wr.Palette(info.BasePalette + playerName).Palette);
			wr.AddPalette(name, pal, info.AllowModifiers, replaceExisting);

			var (h, s, v) = Color.RgbToHsv(ToLinear(color.R), ToLinear(color.G), ToLinear(color.B));

			// The reference paint is assumed to be fully saturated and bright:
			// saturation is shifted down to the player's, and brightness is scaled to the player's.
			wr.SetPaletteColorShift(name, h - info.ReferenceHue, s - 1f, v,
				info.ReferenceHue - info.HueTolerance, info.ReferenceHue + info.HueTolerance);
		}
	}
}
