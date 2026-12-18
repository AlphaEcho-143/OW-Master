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
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	[Desc("Draws the cliff faces between cells of different heights as depth-tested polygons textured from two PNG images, so a tileset needs no cliff wall tiles.",
		"Only the two faces the camera can see are drawn: the one below the down-right edge of a cell (when the cell at x+1 is lower)",
		"and the one below the down-left edge (when the cell at y+1 is lower). The faces follow the corner heights of ramps, so a ramp",
		"that meets the cliff exactly leaves no face and a ramp narrower than the cliff leaves a triangle beside it.",
		"Each texture is an unfolded, flat picture of a stretch of cliff: a face is cut from it a cell at a time and stretched onto the slanted edge,",
		"and a tall cliff repeats the texture every TextureSteps height steps. Isometric maps only.")]
	public class CliffFaceRendererInfo : TraitInfo
	{
		[Desc("Only draws on maps that use one of these tileset ids. Leave empty to draw on every tileset.")]
		public readonly string[] Tilesets = Array.Empty<string>();

		[Desc("PNG for the face below the down-right edge of a cell. It is TextureCells cells wide and TextureSteps height steps tall, " +
			"for example 120 x 75 pixels at the default settings (one cell is 30 pixels wide, one step 15 tall). Any size with that shape works. " +
			"Left to right in the picture is left to right on screen. If a texture can't be loaded, the face is drawn in EastColor instead.")]
		public readonly string EastTexture = "cliff-east.png";

		[Desc("PNG for the face below the down-left edge of a cell. Same shape as EastTexture.")]
		public readonly string SouthTexture = "cliff-south.png";

		[Desc("How many cells wide each texture is. A face takes the slice of the texture that matches its position along the cliff, " +
			"so a long wall shows the whole texture before it repeats.")]
		public readonly int TextureCells = 4;

		[Desc("How many height steps tall each texture is. Cliffs are a multiple of this tall, so each is whole copies of the texture.")]
		public readonly int TextureSteps = 5;

		[Desc("Alternate textures, used for the faces below cells whose tile is one of AltTemplates, so a map can mix two looks of cliff. " +
			"Both must be set and loadable, or the alternate faces use the normal textures. Same shape as EastTexture and SouthTexture.")]
		public readonly string AltEastTexture = "";

		[Desc("Alternate texture for the face below the down-left edge of a cell.")]
		public readonly string AltSouthTexture = "";

		[Desc("Template ids of the tiles that make the faces below their cell use the alternate textures (the editor's alternate rim tile).")]
		public readonly ushort[] AltTemplates = Array.Empty<ushort>();

		[Desc("Colour of the face below the down-right edge of a cell, at the top of each height step. Used if the texture can't be loaded.")]
		public readonly Color EastColor = Color.FromArgb(124, 94, 66);

		[Desc("Colour of the face below the down-left edge of a cell, at the top of each height step. Used if the texture can't be loaded.")]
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

			// Which slice of the texture this face takes, so neighbouring faces along one wall are neighbouring slices
			public int Slice;

			// Whether the cell above the face asks for the alternate textures
			public bool Alt;
		}

		readonly CliffFaceRendererInfo info;
		readonly Map map;
		readonly bool enabled;
		readonly List<Face> faces = new();
		readonly Dictionary<(bool East, bool Alt, int Slice, int Rows), Sprite> sliceCache = new();
		readonly HashSet<ushort> altTemplates;
		readonly SheetBuilder sheetBuilder;
		readonly Sprite eastTexture;
		readonly Sprite southTexture;
		readonly Sprite altEastTexture;
		readonly Sprite altSouthTexture;
		readonly int textureCells;
		bool dirty = true;
		bool disposed;

		/// <summary>Whether this renderer draws on the current map's tileset.</summary>
		public bool Enabled => enabled;

		/// <summary>The textures of a cliff style for previews: the faces below the down-right and down-left edges. Null if the style has none.</summary>
		public (Sprite East, Sprite South)? PreviewTextures(bool alt)
		{
			var east = alt ? altEastTexture : eastTexture;
			var south = alt ? altSouthTexture : southTexture;
			return east != null && south != null ? (east, south) : null;
		}

		public CliffFaceRenderer(World world, CliffFaceRendererInfo info)
		{
			this.info = info;
			map = world.Map;
			enabled = map.Grid.Type == MapGridType.RectangularIsometric &&
				(info.Tilesets.Length == 0 || info.Tilesets.Contains(map.Tileset, StringComparer.OrdinalIgnoreCase));
			textureCells = Math.Max(1, info.TextureCells);
			altTemplates = new HashSet<ushort>(info.AltTemplates);

			if (!enabled)
				return;

			// Both textures or neither: a half-textured cliff would look broken, so fall back to flat colours instead
			var east = LoadTexture(info.EastTexture);
			var south = LoadTexture(info.SouthTexture);
			if (east != null && south != null)
			{
				try
				{
					sheetBuilder = new SheetBuilder(SheetType.BGRA);
					eastTexture = sheetBuilder.Add(east);
					southTexture = sheetBuilder.Add(south);

					// The alternate pair is optional, and only used if both pictures load
					var altEast = LoadTexture(info.AltEastTexture);
					var altSouth = LoadTexture(info.AltSouthTexture);
					if (altEast != null && altSouth != null)
					{
						altEastTexture = sheetBuilder.Add(altEast);
						altSouthTexture = sheetBuilder.Add(altSouth);
					}
				}
				catch (Exception e)
				{
					Log.Write("debug", $"CliffFaceRenderer: could not build the cliff texture sheet: {e.Message}");
					sheetBuilder?.Dispose();
					sheetBuilder = null;
					eastTexture = null;
					southTexture = null;
					altEastTexture = null;
					altSouthTexture = null;
				}
			}
		}

		Png LoadTexture(string filename)
		{
			if (string.IsNullOrEmpty(filename))
				return null;

			try
			{
				if (!map.TryOpen(filename, out var stream))
				{
					Log.Write("debug", $"CliffFaceRenderer: cliff texture {filename} not found, drawing flat colours");
					return null;
				}

				using (stream)
					return new Png(stream);
			}
			catch (Exception e)
			{
				Log.Write("debug", $"CliffFaceRenderer: could not read cliff texture {filename}: {e.Message}");
				return null;
			}
		}

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr)
		{
			if (!enabled)
				return;

			map.Height.CellEntryChanged += OnCellChanged;
			map.Ramp.CellEntryChanged += OnCellChanged;

			// The alternate rim tile changes how the faces under it are drawn
			if (altTemplates.Count > 0)
				map.Tiles.CellEntryChanged += OnCellChanged;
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
			if (altTemplates.Count > 0)
				map.Tiles.CellEntryChanged -= OnCellChanged;

			sheetBuilder?.Dispose();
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
				var alt = altEastTexture != null && altTemplates.Contains(map.Tiles[cell].Type);

				// East: the cell's right and bottom corners against the top and left corners of the cell at x+1
				var east = cell + new CVec(1, 0);
				if (map.Height.Contains(east))
				{
					var dropA = Math.Max(0, CornerZ(cell, 1) - CornerZ(east, 0));
					var dropB = Math.Max(0, CornerZ(cell, 2) - CornerZ(east, 3));
					if (dropA > 0 || dropB > 0)
					{
						var face = MakeFace(centre, ramp, 1, 2, dropA, dropB, true, Mod(-cell.Y, textureCells));
						face.Alt = alt;
						faces.Add(face);
					}
				}

				// South: the cell's left and bottom corners against the top and right corners of the cell at y+1
				var south = cell + new CVec(0, 1);
				if (map.Height.Contains(south))
				{
					var dropA = Math.Max(0, CornerZ(cell, 3) - CornerZ(south, 0));
					var dropB = Math.Max(0, CornerZ(cell, 2) - CornerZ(south, 1));
					if (dropA > 0 || dropB > 0)
					{
						var face = MakeFace(centre, ramp, 3, 2, dropA, dropB, false, Mod(cell.X, textureCells));
						face.Alt = alt;
						faces.Add(face);
					}
				}
			}
		}

		Face MakeFace(WPos centre, CellRamp ramp, int cornerA, int cornerB, int dropA, int dropB, bool east, int slice)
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
				Slice = slice,
			};
		}

		static int Mod(int value, int n)
		{
			return ((value % n) + n) % n;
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

				if (eastTexture != null)
					DrawTextured(wr, face);
				else
					DrawColoured(wr, colorRenderer, face);
			}
		}

		void DrawColoured(WorldRenderer wr, RgbaColorRenderer colorRenderer, Face face)
		{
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

		// The face is cut into pieces one texture tall. Each piece is the texture (or the top part of it, where the face ends
		// part way down) stretched onto the slanted quad between the top and bottom edges of that piece.
		void DrawTextured(WorldRenderer wr, Face face)
		{
			var spriteRenderer = Game.Renderer.WorldSpriteRenderer;
			var section = Math.Max(1, info.TextureSteps) * Step;
			var sections = (Math.Max(face.DropA, face.DropB) + section - 1) / section;
			var textureRows = FaceTexture(face.East, face.Alt).Bounds.Height;

			for (var k = 0; k < sections; k++)
			{
				var fromA = Math.Min(face.DropA, k * section);
				var toA = Math.Min(face.DropA, (k + 1) * section);
				var fromB = Math.Min(face.DropB, k * section);
				var toB = Math.Min(face.DropB, (k + 1) * section);
				if (toA == fromA && toB == fromB)
					continue;

				// Left to right on screen: the down-right face runs from its bottom corner (B) up to its right corner (A),
				// the down-left face from its left corner (A) down to its bottom corner (B)
				var leftPos = face.East ? face.B : face.A;
				var rightPos = face.East ? face.A : face.B;
				var leftFrom = face.East ? fromB : fromA;
				var leftTo = face.East ? toB : toA;
				var rightFrom = face.East ? fromA : fromB;
				var rightTo = face.East ? toA : toB;

				var tl = wr.Screen3DPosition(leftPos - new WVec(0, 0, leftFrom));
				var tr = wr.Screen3DPosition(rightPos - new WVec(0, 0, rightFrom));
				var br = wr.Screen3DPosition(rightPos - new WVec(0, 0, rightTo));
				var bl = wr.Screen3DPosition(leftPos - new WVec(0, 0, leftTo));

				var reach = Math.Max(toA - fromA, toB - fromB);
				var rows = reach >= section ? textureRows : Math.Max(1, (int)Math.Ceiling((double)reach / section * textureRows));
				var sprite = FaceSprite(face.East, face.Alt, face.Slice, rows);
				spriteRenderer.DrawSprite(sprite, null, tl, tr, br, bl, float3.Ones, 1f);
			}
		}

		Sprite FaceTexture(bool east, bool alt)
		{
			if (alt && altEastTexture != null)
				return east ? altEastTexture : altSouthTexture;

			return east ? eastTexture : southTexture;
		}

		Sprite FaceSprite(bool east, bool alt, int slice, int rows)
		{
			var key = (east, alt, slice, rows);
			if (sliceCache.TryGetValue(key, out var sprite))
				return sprite;

			var full = FaceTexture(east, alt);
			var width = Math.Max(1, full.Bounds.Width / textureCells);
			var bounds = new Rectangle(full.Bounds.X + slice * width, full.Bounds.Y, width, Math.Min(rows, full.Bounds.Height));
			sprite = new Sprite(full.Sheet, bounds, full.Channel);
			sliceCache[key] = sprite;
			return sprite;
		}
	}
}
