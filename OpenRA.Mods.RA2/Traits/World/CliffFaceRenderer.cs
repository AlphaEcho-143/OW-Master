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
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	[Desc("Draws the cliff faces between cells of different heights as generated, depth-tested polygons, so a tileset needs no cliff wall tiles.",
		"Only the two faces the camera can see are drawn: the one below the down-right edge of a cell (when the cell at x+1 is lower)",
		"and the one below the down-left edge (when the cell at y+1 is lower). The faces follow the corner heights of ramps, so a ramp",
		"that meets the cliff exactly leaves no face and a ramp narrower than the cliff leaves a triangle beside it.",
		"Isometric maps only.")]
	public class CliffFaceRendererInfo : TraitInfo
	{
		[Desc("Only draws on maps that use one of these tileset ids. Leave empty to draw on every tileset.")]
		public readonly string[] Tilesets = Array.Empty<string>();

		[Desc("Colour of the face below the down-right edge of a cell, at the top of each height step.")]
		public readonly Color EastColor = Color.FromArgb(124, 94, 66);

		[Desc("Colour of the face below the down-left edge of a cell, at the top of each height step.")]
		public readonly Color SouthColor = Color.FromArgb(92, 70, 50);

		[Desc("How much darker the bottom of each height step is than its top (0 to 1).")]
		public readonly float StepShade = 0.18f;

		[Desc("How much darker every second height step is than the one above it (0 to 1), so tall faces show their strata.")]
		public readonly float BandShade = 0.07f;

		public override object Create(ActorInitializer init) { return new CliffFaceRenderer(init.World, this); }
	}

	public sealed class CliffFaceRenderer : IRenderOverlay, IWorldLoaded, INotifyActorDisposing
	{
		// Height of one step in world units: the map's height unit on an isometric grid
		const int Step = 724;

		struct Face
		{
			// The top edge of the face, at its two ends, in world coordinates
			public WPos A, B;

			// How far below the top edge the face reaches at each end, in world units (never negative)
			public int DropA, DropB;
			public bool East;
		}

		readonly CliffFaceRendererInfo info;
		readonly Map map;
		readonly bool enabled;
		readonly List<Face> faces = new();
		bool dirty = true;
		bool disposed;

		public CliffFaceRenderer(World world, CliffFaceRendererInfo info)
		{
			this.info = info;
			map = world.Map;
			enabled = map.Grid.Type == MapGridType.RectangularIsometric &&
				(info.Tilesets.Length == 0 || info.Tilesets.Contains(map.Tileset, StringComparer.OrdinalIgnoreCase));
		}

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr)
		{
			if (!enabled)
				return;

			map.Height.CellEntryChanged += OnCellChanged;
			map.Ramp.CellEntryChanged += OnCellChanged;
		}

		void OnCellChanged(CPos cell)
		{
			dirty = true;
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (disposed || !enabled)
				return;

			map.Height.CellEntryChanged -= OnCellChanged;
			map.Ramp.CellEntryChanged -= OnCellChanged;
			disposed = true;
		}

		// The height of one corner of a cell (0 = top, 1 = right, 2 = bottom, 3 = left), including any ramp
		int CornerZ(CPos cell, int corner)
		{
			var ramp = map.Grid.Ramps[map.Ramp[cell]];
			return Step * map.Height[cell] + ramp.Corners[corner].Z;
		}

		void Rebuild()
		{
			dirty = false;
			faces.Clear();

			foreach (var cell in map.AllCells)
			{
				if (!map.Height.Contains(cell))
					continue;

				var ramp = map.Grid.Ramps[map.Ramp[cell]];
				var centre = map.CenterOfCell(cell);

				// East: the cell's right and bottom corners against the top and left corners of the cell at x+1
				var east = cell + new CVec(1, 0);
				if (map.Height.Contains(east))
				{
					var dropA = Math.Max(0, CornerZ(cell, 1) - CornerZ(east, 0));
					var dropB = Math.Max(0, CornerZ(cell, 2) - CornerZ(east, 3));
					if (dropA > 0 || dropB > 0)
						faces.Add(MakeFace(centre, ramp, 1, 2, dropA, dropB, true));
				}

				// South: the cell's left and bottom corners against the top and right corners of the cell at y+1
				var south = cell + new CVec(0, 1);
				if (map.Height.Contains(south))
				{
					var dropA = Math.Max(0, CornerZ(cell, 3) - CornerZ(south, 0));
					var dropB = Math.Max(0, CornerZ(cell, 2) - CornerZ(south, 1));
					if (dropA > 0 || dropB > 0)
						faces.Add(MakeFace(centre, ramp, 3, 2, dropA, dropB, false));
				}
			}
		}

		Face MakeFace(WPos centre, CellRamp ramp, int cornerA, int cornerB, int dropA, int dropB, bool east)
		{
			// CenterOfCell includes the ramp's centre offset; the corners are relative to the flat height of the cell
			var baseZ = centre.Z - ramp.CenterHeightOffset;
			var a = ramp.Corners[cornerA];
			var b = ramp.Corners[cornerB];
			return new Face
			{
				A = new WPos(centre.X + a.X, centre.Y + a.Y, baseZ + a.Z),
				B = new WPos(centre.X + b.X, centre.Y + b.Y, baseZ + b.Z),
				DropA = dropA,
				DropB = dropB,
				East = east,
			};
		}

		static Color Shade(Color c, float f)
		{
			f = Math.Max(0f, Math.Min(1f, f));
			return Color.FromArgb(c.A, (int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
		}

		void IRenderOverlay.Render(WorldRenderer wr)
		{
			if (!enabled)
				return;

			if (dirty)
				Rebuild();

			if (faces.Count == 0)
				return;

			var tl = wr.Viewport.TopLeft;
			var br = wr.Viewport.BottomRight;
			var colorRenderer = Game.Renderer.WorldRgbaColorRenderer;

			foreach (var face in faces)
			{
				var topA = wr.Screen3DPosition(face.A);
				var topB = wr.Screen3DPosition(face.B);
				var bottomA = wr.Screen3DPosition(face.A - new WVec(0, 0, face.DropA));
				var bottomB = wr.Screen3DPosition(face.B - new WVec(0, 0, face.DropB));

				var minX = Math.Min(topA.X, topB.X);
				var maxX = Math.Max(topA.X, topB.X);
				var minY = Math.Min(topA.Y, topB.Y);
				var maxY = Math.Max(bottomA.Y, bottomB.Y);
				if (maxX < tl.X || minX > br.X || maxY < tl.Y || minY > br.Y)
					continue;

				var color = face.East ? info.EastColor : info.SouthColor;
				var bands = (Math.Max(face.DropA, face.DropB) + Step - 1) / Step;
				for (var k = 0; k < bands; k++)
				{
					// This band runs from k steps below the top edge to k + 1, clipped to how far the face reaches at each end
					var fromA = Math.Min(face.DropA, k * Step);
					var toA = Math.Min(face.DropA, (k + 1) * Step);
					var fromB = Math.Min(face.DropB, k * Step);
					var toB = Math.Min(face.DropB, (k + 1) * Step);
					if (toA == fromA && toB == fromB)
						continue;

					var a0 = wr.Screen3DPosition(face.A - new WVec(0, 0, fromA));
					var b0 = wr.Screen3DPosition(face.B - new WVec(0, 0, fromB));
					var b1 = wr.Screen3DPosition(face.B - new WVec(0, 0, toB));
					var a1 = wr.Screen3DPosition(face.A - new WVec(0, 0, toA));

					var band = Shade(color, 1f - (k % 2) * info.BandShade);
					var low = Shade(band, 1f - info.StepShade);
					colorRenderer.FillRect(a0, b0, b1, a1, band, band, low, low);
				}
			}
		}
	}
}
