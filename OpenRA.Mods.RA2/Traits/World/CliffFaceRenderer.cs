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

		[Desc("How far below the corners of the old faces a straight DiagonalFoot reaches, from 0 (the line through the bottom of the old " +
			"faces' corners) to 1 (the line through the middle of the first row of low cells, which covers every gap but sticks out below the corners).")]
		public readonly float DiagonalFootDepth = 0.5f;

		[Desc("Whether the cells under a smoothed diagonal wall are impassable to ground units in a game, so nothing walks onto the part of the " +
			"cliff that is drawn as wall.")]
		public readonly bool BlockSmoothedCells = true;

		[Desc("The terrain type given to those cells.")]
		public readonly string BlockedTerrainType = "Impassable";

		[Desc("Whether a diagonal cliff that runs straight down the screen gets a flat wall of its own, which faces east or west and is edge-on to the " +
			"camera. Red Alert 2 does not draw those: it only draws the walls that face south, south east and south west. So by default these cliffs " +
			"keep their ordinary south east and south west faces and get no extra wall.")]
		public readonly bool DrawSideWalls = false;

		[Desc("Whether the rim tile of a plateau at a diagonal that runs straight down the screen (see DrawSideWalls) is drawn as a half tile: an east " +
			"facing half (the left half of the diamond) where the plateau ends to the east, a west facing half where it ends to the west, so the top " +
			"ends in a straight edge down the screen.")]
		public readonly bool HalfHeads = true;

		[Desc("With HalfHeads, replaces the separate south east or south west faces of a diagonal that runs down the screen, which hang from the edges " +
			"of the full tiles and so step out beside the half tile rim, with one continuous wall that starts at the straight edge of the half " +
			"tiles. Ignored if DrawSideWalls is on.")]
		public readonly bool AlignSideWalls = true;

		[Desc("The tile templates that have a pair of half tiles. HeadEastTemplates and HeadWestTemplates give, in the same order, the east facing " +
			"and west facing half of each. A tile with no pair is cut in half instead.")]
		public readonly ushort[] HeadTemplates = Array.Empty<ushort>();

		public readonly ushort[] HeadEastTemplates = Array.Empty<ushort>();

		public readonly ushort[] HeadWestTemplates = Array.Empty<ushort>();

		[Desc("Draws the ground (the foot of the cliff) under every smoothed diagonal, whether or not it gets a wall, so there is no gap between " +
			"the top of the plateau and the low ground.")]
		public readonly bool GroundFill = true;

		[Desc("In a game, ground units can't path within this many cells of the foot of a smoothed wall that faces the camera (the diagonal along " +
			"the screen's horizontal), so nothing walks along its base and shows over the wall. 0 turns it off. Cells near ramps are left open.")]
		public readonly int FootBlockRadius = 4;

		[Desc("Cells this close to a ramp are never closed by FootBlockRadius.")]
		public readonly int FootBlockRampClearance = 2;

		[Desc("Terrain types that FootBlockRadius leaves alone, so water stays open to ships.")]
		public readonly string[] FootBlockSkipTerrain = { "Water" };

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

			// A wall that covers the half of cells beside it is drawn at the depth of the plateau's surface, so it covers the rim tiles but
			// not what stands in front of them: the depth of each corner is its world y plus how far it is below the top edge
			public bool PlaneDepth;

			// How far down the texture the top edge of the face is, in world units, so a face can continue the one above it
			public int TextureStart;
		}

		// A ground tile drawn on its own, to fill a gap that a smoothed wall leaves. It is the tile's whole sprite, or only its left half
		struct Fill
		{
			public WPos Origin;
			public Sprite Sprite;
			public string Palette;
			// 0 the whole sprite, -1 only its left half, 1 only its right half
			public int Half;

			// Added to the depth, in world units
			public int DepthBias;
		}

		readonly CliffFaceRendererInfo info;
		readonly Map map;
		readonly bool enabled;
		readonly List<Face> faces = new();
		readonly List<Fill> fills = new();
		readonly Dictionary<(Sprite, int), Sprite> halfSprites = new();
		readonly Dictionary<CPos, (int Half, ushort Type)> headCells = new();
		OpenRA.Mods.Common.Traits.ITiledTerrainRenderer terrainRenderer;
		OpenRA.Mods.Common.Terrain.DefaultTerrain terrainInfo;
		readonly Dictionary<(bool East, bool Alt, int Slice, int RowStart, int Rows), Sprite> sliceCache = new();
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

			// The alternate rim tile changes how the faces under it are drawn, and the ground fills copy the tiles beside them
			if (WatchesTiles)
				map.Tiles.CellEntryChanged += OnCellChanged;

			terrainRenderer = w.WorldActor.TraitOrDefault<OpenRA.Mods.Common.Traits.ITiledTerrainRenderer>();
			terrainInfo = map.Rules.TerrainInfo as OpenRA.Mods.Common.Terrain.DefaultTerrain;

			// In a game the cells under a diagonal wall are closed to ground units, the same way CliffBackImpassabilityLayer closes
			// the cells behind a cliff
			if (w.Type == WorldType.Regular && info.SmoothDiagonals && info.BlockSmoothedCells)
			{
				var blocked = FindDiagonals(false);
				if (blocked != null)
				{
					var terrain = map.Rules.TerrainInfo.GetTerrainIndex(info.BlockedTerrainType);
					foreach (var cell in blocked.Blocked)
						if (map.Contains(cell))
							map.CustomTerrain[cell] = terrain;

					if (info.FootBlockRadius > 0)
						BlockFeet(blocked.Feet);
				}
			}
		}

		// Closes the cells within FootBlockRadius of the cells in front of a camera-facing wall, except near ramps and on water
		void BlockFeet(HashSet<CPos> feet)
		{
			if (feet.Count == 0)
				return;

			var radius = info.FootBlockRadius;
			var clearance = info.FootBlockRampClearance;

			var protectedCells = new HashSet<CPos>();
			foreach (var cell in map.AllCells)
			{
				if (!map.Height.Contains(cell) || map.Ramp[cell] == 0)
					continue;

				for (var dy = -clearance; dy <= clearance; dy++)
					for (var dx = -clearance; dx <= clearance; dx++)
						protectedCells.Add(cell + new CVec(dx, dy));
			}

			var closed = new HashSet<CPos>();
			foreach (var foot in feet)
				for (var dy = -radius; dy <= radius; dy++)
					for (var dx = -radius; dx <= radius; dx++)
					{
						var c = foot + new CVec(dx, dy);
						if (!map.Contains(c) || protectedCells.Contains(c) || info.FootBlockSkipTerrain.Contains(map.GetTerrainInfo(c).Type))
							continue;

						closed.Add(c);
					}

			var terrain = map.Rules.TerrainInfo.GetTerrainIndex(info.BlockedTerrainType);
			foreach (var c in closed)
				map.CustomTerrain[c] = terrain;
		}

		bool WatchesTiles => altTemplates.Count > 0 || (info.SmoothDiagonals && info.GroundFill);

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
			if (WatchesTiles)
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
			fills.Clear();

			var diagonals = info.SmoothDiagonals ? FindDiagonals(true) : null;
			AddFeet(diagonals);
			AddHeadBackdrops(diagonals);
			ApplyHeads(diagonals);

			foreach (var cell in map.AllCells)
			{
				if (!map.Height.Contains(cell))
					continue;

				var ramp = map.Grid.Ramps[map.Ramp[cell]];
				var centre = map.CenterOfCell(cell);
				var alt = altEastTexture != null && altTemplates.Contains(map.Tiles[cell].Type);

				// East: the cell's right and bottom corners against the top and left corners of the cell at x+1
				var east = cell + new CVec(1, 0);
				if (map.Height.Contains(east) && (diagonals == null || !diagonals.SkipEast.Contains(cell)))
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
				if (map.Height.Contains(south) && (diagonals == null || !diagonals.SkipSouth.Contains(cell)))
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

		sealed class DiagonalSet
		{
			// Cells whose east or south face is replaced by a smoothed wall
			public readonly HashSet<CPos> SkipEast = new();
			public readonly HashSet<CPos> SkipSouth = new();

			// Cells under the walls and along their top edge, closed to ground units
			public readonly HashSet<CPos> Blocked = new();

			// The cells in front of a wall that faces the camera, where its foot is
			public readonly HashSet<CPos> Feet = new();

			// Cells that need the low ground drawn under them: how far down it is in height steps, and which neighbour is the low ground
			public readonly Dictionary<CPos, (int Drop, CVec Low)> Foot = new();

			// Cells whose top tile is cut to a half: -1 keeps the left half, 1 keeps the right half
			public readonly Dictionary<CPos, int> Heads = new();
		}

		// Finds the diagonal cliffs and, when addFaces is set, adds a straight wall for each. Three kinds are smoothed, all of them flat
		// plateau edges with the same drop and height along a run of at least two cells:
		// - corner cells side by side along the screen's horizontal, which show a zigzag of down-left and down-right faces
		// - cells that only have a down-right face, one below the other along the screen's vertical
		// - cells that only have a down-left face, one below the other along the screen's vertical
		DiagonalSet FindDiagonals(bool addFaces)
		{
			var tips = new Dictionary<CPos, int>();
			var eastOnly = new Dictionary<CPos, int>();
			var southOnly = new Dictionary<CPos, int>();

			foreach (var cell in map.AllCells)
			{
				var east = cell + new CVec(1, 0);
				var south = cell + new CVec(0, 1);
				if (!map.Height.Contains(cell) || !map.Height.Contains(east) || !map.Height.Contains(south))
					continue;

				if (map.Ramp[cell] != 0 || map.Ramp[east] != 0 || map.Ramp[south] != 0)
					continue;

				var dE = map.Height[cell] - map.Height[east];
				var dS = map.Height[cell] - map.Height[south];
				if (dE > 0 && dE == dS)
					tips[cell] = dE;
				else if (dE > 0 && dS <= 0)
					eastOnly[cell] = dE;
				else if (dS > 0 && dE <= 0)
					southOnly[cell] = dS;
			}

			var result = new DiagonalSet();
			var flat = map.Grid.Ramps[0];

			// Runs along the screen's horizontal: corners side by side
			bool SameTip(CPos a, CPos b)
			{
				return tips.TryGetValue(b, out var other) && other == tips[a] && map.Height[a] == map.Height[b];
			}

			foreach (var cell in tips.Keys)
			{
				if (!SameTip(cell, cell + new CVec(-1, 1)) && !SameTip(cell, cell + new CVec(1, -1)))
					continue;

				result.SkipEast.Add(cell);
				result.SkipSouth.Add(cell);

				// The wall covers the lower half of the cell, so the cell and the plateau cells behind it are closed to ground units
				result.Blocked.Add(cell);
				result.Blocked.Add(cell + new CVec(-1, 0));
				result.Blocked.Add(cell + new CVec(0, -1));
				result.Blocked.Add(cell + new CVec(-1, -1));
				result.Feet.Add(cell + new CVec(1, 0));
				result.Feet.Add(cell + new CVec(0, 1));
				result.Foot[cell] = (tips[cell], new CVec(1, 0));

				if (addFaces)
					AddTipWall(cell, tips[cell], flat);
			}

			// Runs along the screen's vertical: cells one below the other
			AddVerticalWalls(eastOnly, true, result, flat, addFaces);

			AddVerticalWalls(southOnly, false, result, flat, addFaces);

			return result.Blocked.Count > 0 || result.SkipEast.Count > 0 || result.SkipSouth.Count > 0 ? result : null;
		}

		void AddTipWall(CPos cell, int dropSteps, CellRamp flat)
		{
			var left = flat.Corners[3];
			var right = flat.Corners[1];
			var bottom = flat.Corners[2];

			var centre = map.CenterOfCell(cell);
			var alt = altEastTexture != null && altTemplates.Contains(map.Tiles[cell].Type);

			// The top edge is straight, through the middle of the cell. The foot is the straight line through the middle of the first row
			// of low cells (the corner of the cell lowered by the cliff, half a cell further down), or the zigzag the old faces had
			var drop = dropSteps * Step;
			var valley = drop + bottom.Y;
			var foot = info.DiagonalFoot ? drop + (int)(bottom.Y * Math.Max(0f, Math.Min(1f, info.DiagonalFootDepth))) : drop;
			var deep = info.DiagonalFoot ? foot : valley;
			var footLeft = foot;
			var footRight = foot;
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

		// The foot of every smoothed diagonal: the low ground drawn where it would be if the plateau were not there. Copies of the plateau
		// cells at the edge, and of the cells behind them, are drawn at the height of the low ground with the low ground's tile. Each is
		// behind everything at its own depth, so only the part that nothing on the plateau covers shows.
		void AddFeet(DiagonalSet set)
		{
			if (set == null || !info.GroundFill)
				return;

			var done = new HashSet<(CPos, int)>();
			foreach (var pair in set.Foot)
			{
				var cell = pair.Key;
				var drop = pair.Value.Drop;
				var low = cell + pair.Value.Low;
				var top = map.CenterOfCell(cell);

				// One row of cells behind the edge is 30 pixels of screen, a height step is 15
				var rows = drop / 2 + 1;
				for (var i = 0; i <= rows; i++)
				{
					var c = cell - new CVec(i, i);
					if (!map.Height.Contains(c) || map.Ramp[c] != 0 || map.Height[c] < map.Height[cell])
						break;

					if (!done.Add((c, drop)))
						continue;

					var centre = map.CenterOfCell(c);
					AddFill(new WPos(centre.X, centre.Y, top.Z - drop * Step), low, pair.Value.Low, 0, -32);
				}
			}
		}

		// Draws the rim tiles at the diagonals as half tiles: the tile set's own half tile where it has one, else the tile cut in half
		void ApplyHeads(DiagonalSet set)
		{
			if (!(terrainRenderer is OpenRA.Mods.Common.Traits.TerrainRenderer renderer))
				return;

			var next = info.HalfHeads && set != null ? set.Heads : new Dictionary<CPos, int>();
			foreach (var cell in headCells.Keys.ToList())
			{
				if (next.ContainsKey(cell))
					continue;

				renderer.SetCellTile(cell, null);
				renderer.SetCellHalf(cell, 0);
				headCells.Remove(cell);
			}

			foreach (var pair in next)
			{
				var cell = pair.Key;
				var half = pair.Value;
				var type = map.Tiles[cell].Type;
				if (headCells.TryGetValue(cell, out var applied) && applied.Half == half && applied.Type == type)
					continue;

				var index = Array.IndexOf(info.HeadTemplates, type);
				var pairs = half < 0 ? info.HeadEastTemplates : info.HeadWestTemplates;
				if (index >= 0 && index < pairs.Length && terrainInfo != null && terrainInfo.Templates.ContainsKey(pairs[index]))
				{
					renderer.SetCellHalf(cell, 0);
					renderer.SetCellTile(cell, new TerrainTile(pairs[index], 0));
				}
				else
				{
					renderer.SetCellTile(cell, null);
					renderer.SetCellHalf(cell, half);
				}

				headCells[cell] = (half, type);
			}
		}

		// The first plain ground tile at the cell or further along back: not a cliff rim tile, so the fill looks like the ground
		TerrainTile GroundTile(CPos cell, CVec back)
		{
			for (var i = 0; i < 4; i++)
			{
				var c = cell + new CVec(back.X * i, back.Y * i);
				if (!map.Tiles.Contains(c))
					break;

				if (!altTemplates.Contains(map.Tiles[c].Type) && map.GetTerrainInfo(c).Type != "Cliff")
					return map.Tiles[c];
			}

			return map.Tiles[cell];
		}

		// The half of a head cell's tile that is not drawn leaves a hole, and where nothing is behind it (a corner where the diagonal meets
		// a straight wall) the hole is black. So that half is drawn as low ground, deep behind everything: wherever real terrain is
		// behind the hole that shows instead, and the backdrop only shows where there is none.
		void AddHeadBackdrops(DiagonalSet set)
		{
			if (set == null || !info.HalfHeads || !info.GroundFill)
				return;

			foreach (var pair in set.Heads)
			{
				if (!set.Foot.TryGetValue(pair.Key, out var foot))
					continue;

				var centre = map.CenterOfCell(pair.Key);

				// The ground behind the hole is one drop lower, and the screen position of a drop of d steps is 724 * d world units of depth
				AddFill(centre, pair.Key + foot.Low, foot.Low, -pair.Value, -(724 * foot.Drop + 724));
			}
		}

		void AddFill(WPos origin, CPos tileCell, CVec back, int half, int depthBias)
		{
			if (!info.GroundFill || terrainRenderer == null || terrainInfo == null || !map.Tiles.Contains(tileCell))
				return;

			var tile = GroundTile(tileCell, back);

			// A half is the tile set's own half tile where it has one, else the ground tile cut in half
			var cut = half;
			if (half != 0)
			{
				var index = Array.IndexOf(info.HeadTemplates, tile.Type);
				var pairs = half < 0 ? info.HeadEastTemplates : info.HeadWestTemplates;
				if (index >= 0 && index < pairs.Length && terrainInfo.Templates.ContainsKey(pairs[index]))
				{
					tile = new TerrainTile(pairs[index], 0);
					cut = 0;
				}
			}

			var sprite = terrainRenderer.TileSprite(tile, 0);
			if (sprite == null || sprite == terrainRenderer.MissingTile)
				return;

			var palette = terrainInfo.Palette;
			if (terrainInfo.Templates.TryGetValue(tile.Type, out var template) &&
				template is OpenRA.Mods.Common.Terrain.DefaultTerrainTemplateInfo defaultTemplate && defaultTemplate.Palette != null)
				palette = defaultTemplate.Palette;

			fills.Add(new Fill { Origin = origin, Sprite = sprite, Palette = palette, Half = cut, DepthBias = depthBias });
		}

		void AddVerticalWalls(Dictionary<CPos, int> only, bool east, DiagonalSet result, CellRamp flat, bool addFaces)
		{
			var step = new CVec(1, 1);

			bool Same(CPos a, CPos b)
			{
				return only.TryGetValue(b, out var other) && other == only[a] && map.Height[a] == map.Height[b];
			}

			foreach (var start in only.Keys)
			{
				// Start at the top of a run
				if (Same(start, start - step))
					continue;

				var chain = new List<CPos> { start };
				while (Same(start, chain[chain.Count - 1] + step))
					chain.Add(chain[chain.Count - 1] + step);

				if (chain.Count < 2)
					continue;

				var aligned = !info.DrawSideWalls && info.AlignSideWalls && info.HalfHeads;
				foreach (var cell in chain)
				{
					result.Foot[cell] = (only[start], east ? new CVec(1, 0) : new CVec(0, 1));

					// Without the band wall the cells keep their own south east or south west faces, unless the wall is aligned to the half tiles
					if (!info.DrawSideWalls)
					{
						result.Heads[cell] = east ? -1 : 1;
						if (aligned)
							(east ? result.SkipEast : result.SkipSouth).Add(cell);

						continue;
					}

					(east ? result.SkipEast : result.SkipSouth).Add(cell);

					// The wall covers the half of the cell beside it, so the cell and the plateau cell behind it are closed to ground units
					result.Blocked.Add(cell);
					result.Blocked.Add(cell + new CVec(east ? -1 : 1, 0));
				}

				if (addFaces && (info.DrawSideWalls || aligned))
					AddVerticalWall(chain, only[start], east, flat, aligned);
			}
		}

		// One wall for a run of cells under each other. Seen from the camera such a cliff is edge-on, so it is drawn as a band a cell
		// wide that covers the half of each rim cell on its side and the notches between them. It is two faces: the top part, drawn at
		// the depth of the plateau surface so it covers the rim tiles, and the part below, drawn upright like any other face.
		void AddVerticalWall(List<CPos> chain, int dropSteps, bool east, CellRamp flat, bool aligned = false)
		{
			var first = chain[0];
			var last = chain[chain.Count - 1];
			var outer = east ? flat.Corners[1] : flat.Corners[3];
			var apex = flat.Corners[0];
			var bottom = flat.Corners[2];

			var firstCentre = map.CenterOfCell(first);
			var lastCentre = map.CenterOfCell(last);
			var alt = altEastTexture != null && altTemplates.Contains(map.Tiles[first].Type);
			var slice = east ? Mod(-first.Y, textureCells) : Mod(first.X, textureCells);
			var drop = dropSteps * Step;

			var topA = new WPos(firstCentre.X + outer.X, firstCentre.Y + outer.Y, firstCentre.Z);
			var topB = new WPos(firstCentre.X + apex.X, firstCentre.Y + apex.Y, firstCentre.Z);

			// The world y of the bottom corner of the last cell: where the rows of rim cells end on the screen
			var end = lastCentre.Y + bottom.Y;
			var capA = end - topA.Y;
			var capB = end - topB.Y;
			var totalA = lastCentre.Y + outer.Y - topA.Y + drop;
			var totalB = end - topB.Y + drop;

			// Aligned to half tile rims: one face from the straight edge of the half tiles, with no cap over the rim cells
			if (aligned)
			{
				faces.Add(new Face
				{
					A = topA,
					B = topB,
					DropA = totalA,
					DropB = totalB,
					East = east,
					Slice = slice,
					Alt = alt,
					HasDepth = true,
					DepthY = end - 64,
				});

				return;
			}

			faces.Add(new Face
			{
				A = topA,
				B = topB,
				DropA = capA,
				DropB = capA,
				East = east,
				Slice = slice,
				Alt = alt,
				PlaneDepth = true,
			});

			faces.Add(new Face
			{
				A = topA - new WVec(0, 0, capA),
				B = topB - new WVec(0, 0, capA),
				DropA = totalA - capA,
				DropB = totalB - capA,
				East = east,
				Slice = slice,
				Alt = alt,
				TextureStart = capA,
				HasDepth = true,
				DepthY = end - 64,
			});
		}

		float3 Place(WorldRenderer wr, Face face, WPos pos, int drop)
		{
			var p = wr.Screen3DPosition(pos);
			var k = (float)wr.TileSize.Height / wr.TileScale;
			if (face.PlaneDepth)
				return new float3(p.X, p.Y, (pos.Y + drop + 16) * k);

			return face.HasDepth ? new float3(p.X, p.Y, face.DepthY * k) : p;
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

			if (faces.Count == 0 && fills.Count == 0)
				return;

			var tl = wr.Viewport.TopLeft;
			var br = wr.Viewport.BottomRight;
			var colorRenderer = Game.Renderer.WorldRgbaColorRenderer;

			DrawFills(wr);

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

		void DrawFills(WorldRenderer wr)
		{
			if (fills.Count == 0)
				return;

			var spriteRenderer = Game.Renderer.WorldSpriteRenderer;
			var tl = wr.Viewport.TopLeft;
			var br = wr.Viewport.BottomRight;
			var k = (float)wr.TileSize.Height / wr.TileScale;

			foreach (var fill in fills)
			{
				var full = fill.Sprite;
				var p = wr.Screen3DPosition(fill.Origin) + (full.Offset - 0.5f * full.Size);
				var width = fill.Half != 0 ? full.Size.X / 2 : full.Size.X;
				var height = full.Size.Y;

				// The right half starts half way across the tile
				if (fill.Half > 0)
					p = new float3(p.X + width, p.Y, p.Z);

				if (p.X + width < tl.X || p.X > br.X || p.Y + height < tl.Y || p.Y > br.Y)
					continue;

				var sprite = fill.Half != 0 ? HalfSprite(full, fill.Half) : full;
				var z = p.Z + fill.DepthBias * k;

				// The same palette and lighting the terrain layer gives the tile
				var palette = wr.Palette(fill.Palette);
				var direct = full.Channel == TextureChannel.RGBA;
				if (direct && !(palette?.HasColorShift ?? false))
					palette = null;

				var tint = float3.Ones;
				if (wr.TerrainLighting != null)
					tint = direct ? wr.TerrainLighting.TileTintAt(fill.Origin) : wr.TerrainLighting.TintAt(fill.Origin);

				spriteRenderer.DrawSprite(sprite, palette,
					new float3(p.X, p.Y, z), new float3(p.X + width, p.Y, z),
					new float3(p.X + width, p.Y + height, z), new float3(p.X, p.Y + height, z), tint, 1f);
			}
		}

		// The left half of a tile's sprite, which on an isometric tile is the triangle from its top and bottom corners to its left corner
		Sprite HalfSprite(Sprite full, int side)
		{
			if (halfSprites.TryGetValue((full, side), out var half))
				return half;

			var b = full.Bounds;
			var width = Math.Max(1, b.Width / 2);
			half = new Sprite(full.Sheet, new Rectangle(side < 0 ? b.X : b.X + b.Width - width, b.Y, width, b.Height), full.Channel);
			halfSprites[(full, side)] = half;
			return half;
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

				var a0 = Place(wr, face, face.A - new WVec(0, 0, fromA), fromA);
				var b0 = Place(wr, face, face.B - new WVec(0, 0, fromB), fromB);
				var b1 = Place(wr, face, face.B - new WVec(0, 0, toB), toB);
				var a1 = Place(wr, face, face.A - new WVec(0, 0, toA), toA);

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
			var start = face.TextureStart;
			var firstSection = start / section;
			var endSection = (start + Math.Max(face.DropA, face.DropB) + section - 1) / section;
			var textureRows = FaceTexture(face.East, face.Alt).Bounds.Height;

			for (var k = firstSection; k < endSection; k++)
			{
				var fromA = Math.Min(face.DropA, Math.Max(0, k * section - start));
				var toA = Math.Min(face.DropA, Math.Max(0, (k + 1) * section - start));
				var fromB = Math.Min(face.DropB, Math.Max(0, k * section - start));
				var toB = Math.Min(face.DropB, Math.Max(0, (k + 1) * section - start));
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

				var tl = Place(wr, face, leftPos - new WVec(0, 0, leftFrom), leftFrom);
				var tr = Place(wr, face, rightPos - new WVec(0, 0, rightFrom), rightFrom);
				var br = Place(wr, face, rightPos - new WVec(0, 0, rightTo), rightTo);
				var bl = Place(wr, face, leftPos - new WVec(0, 0, leftTo), leftTo);

				// A face that continues one above starts part way down the texture
				var skipped = Math.Max(0, start - k * section);
				var rowStart = Math.Min(textureRows - 1, (int)((double)skipped / section * textureRows));
				var reach = Math.Max(toA - fromA, toB - fromB);
				var rows = reach >= section - skipped ? textureRows - rowStart : Math.Max(1, (int)Math.Ceiling((double)reach / section * textureRows));
				var sprite = FaceSprite(face.East, face.Alt, face.Slice, rowStart, rows);
				spriteRenderer.DrawSprite(sprite, null, tl, tr, br, bl, float3.Ones, 1f);
			}
		}

		Sprite FaceTexture(bool east, bool alt)
		{
			if (alt && altEastTexture != null)
				return east ? altEastTexture : altSouthTexture;

			return east ? eastTexture : southTexture;
		}

		Sprite FaceSprite(bool east, bool alt, int slice, int rowStart, int rows)
		{
			var key = (east, alt, slice, rowStart, rows);
			if (sliceCache.TryGetValue(key, out var sprite))
				return sprite;

			var full = FaceTexture(east, alt);
			var width = Math.Max(1, full.Bounds.Width / textureCells);
			var bounds = new Rectangle(full.Bounds.X + slice * width, full.Bounds.Y + rowStart, width, Math.Max(1, Math.Min(rows, full.Bounds.Height - rowStart)));
			sprite = new Sprite(full.Sheet, bounds, full.Channel);
			sliceCache[key] = sprite;
			return sprite;
		}
	}
}
