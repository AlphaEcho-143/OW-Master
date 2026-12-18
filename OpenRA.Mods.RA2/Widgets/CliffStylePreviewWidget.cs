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
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	// Shows the cliff textures of one cliff style (the east and south faces side by side) in the map editor's cliff style window
	public class CliffStylePreviewWidget : Widget
	{
		[Desc("Which cliff style: 0 is the standard cliff, 1 the alternate cliff.")]
		public int Style = 0;

		readonly World world;

		[ObjectCreator.UseCtor]
		public CliffStylePreviewWidget(World world)
		{
			this.world = world;
		}

		protected CliffStylePreviewWidget(CliffStylePreviewWidget other)
			: base(other)
		{
			world = other.world;
			Style = other.Style;
		}

		public override Widget Clone() { return new CliffStylePreviewWidget(this); }

		public override void Draw()
		{
			var renderer = world.WorldActor.TraitsImplementing<CliffFaceRenderer>().FirstOrDefault(r => r.Enabled && r.PreviewTextures(Style == 1) != null);
			var textures = renderer?.PreviewTextures(Style == 1);
			if (textures == null)
				return;

			var bounds = RenderBounds;
			var (east, south) = textures.Value;

			// Both faces side by side, as large as fits without stretching them
			var gap = 6;
			var scale = System.Math.Min((bounds.Width - gap) / (east.Size.X + south.Size.X), bounds.Height / System.Math.Max(east.Size.Y, south.Size.Y));
			var eastSize = new float2(east.Size.X, east.Size.Y) * scale;
			var southSize = new float2(south.Size.X, south.Size.Y) * scale;
			var totalWidth = eastSize.X + gap + southSize.X;
			var x = bounds.X + (bounds.Width - totalWidth) / 2;
			var y = bounds.Y + (bounds.Height - System.Math.Max(eastSize.Y, southSize.Y)) / 2;

			WidgetUtils.DrawSprite(east, new float2(x, y), eastSize);
			WidgetUtils.DrawSprite(south, new float2(x + eastSize.X + gap, y), southSize);
		}
	}
}
