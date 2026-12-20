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

		[Desc("Smooths diagonal cliffs. Where two or more cells in a row along the screen's horizontal (a cliff that runs diagonally across the map " +
			"and faces the camera) are each a corner of their plateau, the zigzag of down-left and down-right faces is replaced by one straight wall. " +
			"The wall starts at the middle of those cells and ends at the middle of the first row of low cells, so it takes the lower half of the rim " +
			"cells and the upper half of the low cells, like a pair of diagonal cliff tiles.")]
		public readonly bool SmoothDiagonals = true;

		[Desc("Whether a smoothed diagonal wall also ends in a straight line at its foot. The wall then reaches down to the middle of the first row of " +
			"low cells, so the ground meets it diagonally. If false the foot keeps the zigzag of the old faces.")]
		public readonly bool DiagonalFoot = true;

		[Desc("Whether the cells under a smoothed diagonal wall are impassable to ground units in a game, so nothing walks onto the part of the " +
			"cliff that is drawn as wall.")]
		public readonly bool BlockSmoothedCells = true;

		[Desc("The terrain type given to those cells.")]
		public readonly string BlockedTerrainType = "Impassable";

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

			// A smoothed diagonal wall covers the lower half of its rim cells, so it is drawn at one depth (the world y of the
			// rim row's bottom corners, a little in front of the rim tiles and a little behind anything standing on the low row)
			public bool HasDepth;
			public int DepthY;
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

			// In a game the cells under a diagonal wall are closed to ground units, the same way CliffBackImpassabilityLayer closes
			// the cells behind a cliff
			if (w.Type == WorldType.Regular && info.SmoothDiagonals && info.BlockSmoothedCells)
			{
				var blocked = AddDiagonalWalls(false);
				if (blocked != null)
				{
					var terrain = map.Rules.TerrainInfo.GetTerrainIndex(info.BlockedTerrainType);
					foreach (var cell in blocked)
						map.CustomTerrain[cell] = terrain;
				}
			}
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

			var smoothed = info.SmoothDiagonals ? AddDiagonalWalls() : null;

			foreach (var cell in map.AllCells)
			{
				if (!map.Height.Contains(cell))
					continue;

				var ramp = map.Grid.Ramps[map.Ramp[cell]];
				var centre = map.CenterOfCell(cell);
				var alt = altEastTexture != null && altTemplates.Contains(map.Tiles[cell].Type);

				// East: the cell's right and bottom corners against the top and left corners of the cell at x+1
				var east = cell + new CVec(1, 0);
				if (map.Height.Contains(east) && (smoothed == null || !smoothed.Contains(cell)))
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
				if (map.Height.Contains(south) && (smoothed == null || !smoothed.Contains(cell)))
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

		// How far a flat cell that is the corner of its plateau stands above both the cell at x+1 and the cell at y+1, in height
		// steps: 0 unless the two drops are the same and the four cells are flat.
		int TipDrop(CPos cell)
		{
			var east = cell + new CVec(1, 0);
			var south = cell + new CVec(0, 1);
			if (!map.Height.Contains(cell) || !map.Height.Contains(east) || !map.Height.Contains(south))
				return 0;

			if (map.Ramp[cell] != 0 || map.Ramp[east] != 0 || map.Ramp[south] != 0)
				return 0;

			var dE = map.Height[cell] - map.Height[east];
			var dS = map.Height[cell] - map.Height[south];
			return dE > 0 && dE == dS ? dE : 0;
		}

		// Finds runs of two or more corner cells side by side on one screen row (neighbours along (-1, +1)) with the same height and
		// drop, adds one straight wall for each, and returns the cells whose own faces it replaces.
		HashSet<CPos> AddDiagonalWalls(bool addFaces = true)
		{
			var drops = new Dictionary<CPos, int>();
			foreach (var cell in map.AllCells)
			{
				var drop = TipDrop(cell);
				if (drop > 0)
					drops[cell] = drop;
			}

			if (drops.Count < 2)
				return null;

			bool Same(CPos a, CPos b)
			{
				return drops.TryGetValue(b, out var other) && other == drops[a] && map.Height[a] == map.Height[b];
			}

			var smoothed = new HashSet<CPos>();
			var flat = map.Grid.Ramps[0];
			var left = flat.Corners[3];
			var right = flat.Corners[1];
			var bottom = flat.Corners[2];

			foreach (var cell in drops.Keys)
			{
				// Only a run's cells next to a cell of the same kind count
				if (!Same(cell, cell + new CVec(-1, 1)) && !Same(cell, cell + new CVec(1, -1)))
					continue;

				smoothed.Add(cell);
				if (!addFaces)
					continue;

				var centre = map.CenterOfCell(cell);
				var alt = altEastTexture != null && altTemplates.Contains(map.Tiles[cell].Type);

				// The top edge is straight, but the bottom edge is the one the old faces had: the full drop at the cell's left and right
				// corners and one step more below the middle, where the cell at x+1 and the cell at y+1 meet, so the wall ends exactly
				// where the ground starts
				var drop = drops[cell] * Step;
				var deep = drop + Step;
				var footLeft = info.DiagonalFoot ? deep : drop;
				var footRight = footLeft;
				var depth = centre.Y + bottom.Y - 64;
				var d = cell.X - cell.Y;

				// Two halves, left corner to middle and middle to right corner, so each takes a slice of the texture like the old faces
				faces.Add(new Face
				{
					A = new WPos(centre.X + left.X, centre.Y + left.Y, centre.Z),
					B = centre,
					DropA = footLeft,
					DropB = deep,
					East = false,
					Slice = Mod(2 * d - 1, textureCells),
					Alt = alt,
					HasDepth = true,
					DepthY = depth,
				});

				faces.Add(new Face
				{
					A = centre,
					B = new WPos(centre.X + right.X, centre.Y + right.Y, centre.Z),
					DropA = deep,
					DropB = footRight,
					East = false,
					Slice = Mod(2 * d, textureCells),
					Alt = alt,
					HasDepth = true,
					DepthY = depth,
				});
			}

			return smoothed.Count > 0 ? smoothed : null;
		}

		float3 Place(WorldRenderer wr, Face face, WPos pos)
		{
			var p = wr.Screen3DPosition(pos);
			return face.HasDepth ? new float3(p.X, p.Y, face.DepthY * (float)wr.TileSize.Height / wr.TileScale) : p;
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

				var a0 = Place(wr, face, face.A - new WVec(0, 0, fromA));
				var b0 = Place(wr, face, face.B - new WVec(0, 0, fromB));
				var b1 = Place(wr, face, face.B - new WVec(0, 0, toB));
				var a1 = Place(wr, face, face.A - new WVec(0, 0, toA));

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

				var tl = Place(wr, face, leftPos - new WVec(0, 0, leftFrom));
				var tr = Place(wr, face, rightPos - new WVec(0, 0, rightFrom));
				var br = Place(wr, face, rightPos - new WVec(0, 0, rightTo));
				var bl = Place(wr, face, leftPos - new WVec(0, 0, leftTo));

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
