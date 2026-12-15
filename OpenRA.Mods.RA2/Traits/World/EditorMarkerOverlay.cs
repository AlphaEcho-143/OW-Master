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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.EditorWorld)]
	[Desc("Draws a labelled ring over marker actors (spawn points, waypoints) in the map editor, independent of their sprites. Attach to EditorWorld.")]
	public class EditorMarkerOverlayInfo : TraitInfo
	{
		[Desc("Actor types to mark.")]
		public readonly HashSet<string> Actors = new();

		[Desc("Label text. With Numbered, the marker's position in the list is appended.")]
		public readonly string Label = "";

		public readonly bool Numbered = true;

		public readonly Color Color = Color.Yellow;

		public readonly WDist Radius = new(448);

		public readonly string Font = "TinyBold";

		public override object Create(ActorInitializer init) { return new EditorMarkerOverlay(this); }
	}

	public class EditorMarkerOverlay : IRenderAnnotations
	{
		readonly EditorMarkerOverlayInfo info;
		EditorActorLayer layer;

		public EditorMarkerOverlay(EditorMarkerOverlayInfo info)
		{
			this.info = info;
		}

		bool IRenderAnnotations.SpatiallyPartitionable => false;

		IEnumerable<IRenderable> IRenderAnnotations.RenderAnnotations(Actor self, WorldRenderer wr)
		{
			if (wr.World.Type != WorldType.Editor)
				yield break;

			layer ??= wr.World.WorldActor.TraitOrDefault<EditorActorLayer>();
			if (layer == null)
				yield break;

			var font = Game.Renderer.Fonts[info.Font];
			var index = 0;
			foreach (var preview in layer.AllPreviews)
			{
				if (!info.Actors.Contains(preview.Info.Name))
					continue;

				index++;
				var text = info.Numbered ? $"{info.Label} {index}" : info.Label;
				yield return new CircleAnnotationRenderable(preview.CenterPosition, info.Radius, 2, info.Color);
				yield return new TextAnnotationRenderable(font, preview.CenterPosition + new WVec(0, 0, 640), 0, info.Color, text);
			}
		}
	}
}
