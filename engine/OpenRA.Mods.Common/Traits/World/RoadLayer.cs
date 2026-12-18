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
using System.Globalization;
using System.Linq;
using System.Text;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World | SystemActors.EditorWorld)]
	[Desc("Roads drawn over the ground. A road cell shows the road tile that joins it to the road cells beside it, in the shape of the " +
		"ground under it, so roads run cleanly over ramps. Needs the road templates in the tileset. The map editor's road brush " +
		"saves the road cells into the map's rules (World: RoadLayer: Cells).")]
	public class RoadLayerInfo : TraitInfo, ILobbyCustomRulesIgnore
	{
		[Desc("Template id of the road tile on flat ground with no neighbours. The connections are added to it as a mask: " +
			"1 = the cell at y-1, 2 = x+1, 4 = y+1, 8 = x-1.")]
		public readonly ushort FlatTemplate = 600;

		[Desc("Template id of the road tile on ramp type 1 with no neighbours. Each following ramp type is 16 higher, then the mask is added.")]
		public readonly ushort RampTemplate = 616;

		[Desc("Template id of the wide road's side tile on flat ground. The ramp type (0 for flat, 1 to 20) times 256, the sides (1 = y-1, 2 = x+1, 4 = y+1, 8 = x-1 " +
			"that are not wide road) times 16 and the notched inner corners (1 = x-1,y-1, 2 = x+1,y-1, 4 = x+1,y+1, 8 = x-1,y+1) are added to it.")]
		public readonly ushort WideSideTemplate = 1000;

		[Desc("Template id of the wide road's middle tile. The ramp type (0 for flat, 1 to 20) times 16 and the connection mask are added to it.")]
		public readonly ushort WideCenterTemplate = 6400;

		[Desc("Terrain types that never show a road.")]
		public readonly string[] BlockedTerrain = { "Cliff", "Water" };

		[Desc("The road cells, as x:y pairs separated by spaces. Written by the map editor.")]
		public readonly string Cells = "";

		[Desc("The middle cells of wide roads, as x:y pairs separated by spaces. A wide road is these cells and the cells around them, three tiles across. Written by the map editor.")]
		public readonly string WideCells = "";

		public override object Create(ActorInitializer init) { return new RoadLayer(init.Self, this); }
	}

	public enum RoadKind : byte { None, Narrow, Wide }

	public class RoadLayer : IWorldLoaded, IRenderOverlay, INotifyActorDisposing
	{
		const string WorldKey = "World";
		const string TraitName = "RoadLayer";

		readonly RoadLayerInfo info;
		readonly World world;
		readonly Map map;
		readonly HashSet<CPos> roads = new();
		readonly HashSet<CPos> wideRoads = new();

		WorldRenderer worldRenderer;
		ITiledTerrainRenderer terrainRenderer;
		TerrainSpriteLayer spriteLayer;
		PaletteReference palette;
		bool enabled;
		bool wideEnabled;
		bool disposed;

		public RoadLayer(Actor self, RoadLayerInfo info)
		{
			this.info = info;
			world = self.World;
			map = world.Map;
		}

		public bool Enabled => enabled;

		public bool WideEnabled => wideEnabled;

		/// <summary>What the editor has painted on this cell: the narrow road, the middle of a wide road, or nothing.</summary>
		public RoadKind KindAt(CPos cell)
		{
			return wideRoads.Contains(cell) ? RoadKind.Wide : roads.Contains(cell) ? RoadKind.Narrow : RoadKind.None;
		}

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr)
		{
			worldRenderer = wr;
			terrainRenderer = w.WorldActor.TraitOrDefault<ITiledTerrainRenderer>();
			var terrainInfo = map.Rules.TerrainInfo as ITemplatedTerrainInfo;

			// A tileset without the road templates simply has no roads
			enabled = terrainRenderer != null && terrainInfo != null && terrainInfo.Templates.ContainsKey(info.FlatTemplate);
			if (!enabled)
				return;

			wideEnabled = terrainInfo.Templates.ContainsKey(info.WideSideTemplate) && terrainInfo.Templates.ContainsKey(info.WideCenterTemplate);

			var paletteName = (terrainInfo as DefaultTerrain)?.Palette ?? TileSet.TerrainPaletteInternalName;
			palette = wr.Palette(paletteName);

			var first = terrainRenderer.TileSprite(new TerrainTile(info.FlatTemplate, 0));
			var empty = new Sprite(first.Sheet, Rectangle.Empty, TextureChannel.Alpha);
			spriteLayer = new TerrainSpriteLayer(w, wr, empty, first.BlendMode, w.Type != WorldType.Editor);

			// The editor world has no rules of its own for the map's roads, so it reads them from the map
			var editing = w.Type == WorldType.Editor;
			Parse(roads, editing ? ReadFromMap("Cells") : info.Cells);
			Parse(wideRoads, editing ? ReadFromMap("WideCells") : info.WideCells);

			foreach (var cell in roads.Concat(wideRoads).ToList())
				RefreshAround(cell);

			map.Tiles.CellEntryChanged += Refresh;
		}

		void Parse(HashSet<CPos> set, string text)
		{
			set.Clear();
			if (string.IsNullOrWhiteSpace(text))
				return;

			foreach (var token in text.Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
			{
				var parts = token.Split(':');
				if (parts.Length == 2
					&& int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
					&& int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)
					&& map.Tiles.Contains(new CPos(x, y)))
					set.Add(new CPos(x, y));
			}
		}

		MiniYamlNode FindNode(bool create)
		{
			var rules = map.RuleDefinitions;
			var worldNode = rules.Nodes.FirstOrDefault(n => n.Key == WorldKey);
			if (worldNode == null)
			{
				if (!create)
					return null;

				worldNode = new MiniYamlNode(WorldKey, new MiniYaml(""));
				rules.Nodes.Add(worldNode);
			}

			var traitNode = worldNode.Value.Nodes.FirstOrDefault(n => n.Key == TraitName);
			if (traitNode == null && create)
			{
				traitNode = new MiniYamlNode(TraitName, new MiniYaml(""));
				worldNode.Value.Nodes.Add(traitNode);
			}

			return traitNode;
		}

		string ReadFromMap(string key)
		{
			var node = FindNode(false);
			var cells = node?.Value.Nodes.FirstOrDefault(n => n.Key == key);
			return cells?.Value.Value ?? "";
		}

		static string Join(HashSet<CPos> set)
		{
			var sb = new StringBuilder();
			foreach (var c in set.OrderBy(c => c.Y).ThenBy(c => c.X))
			{
				if (sb.Length > 0)
					sb.Append(' ');

				sb.Append(c.X.ToString(CultureInfo.InvariantCulture)).Append(':').Append(c.Y.ToString(CultureInfo.InvariantCulture));
			}

			return sb.ToString();
		}

		// Writes the road cells into the map's rules so they are saved with it
		void Save()
		{
			if (roads.Count == 0 && wideRoads.Count == 0)
			{
				var existing = FindNode(false);
				if (existing != null)
				{
					var worldNode = map.RuleDefinitions.Nodes.First(n => n.Key == WorldKey);
					worldNode.Value.Nodes.Remove(existing);
					if (worldNode.Value.Nodes.Count == 0 && string.IsNullOrEmpty(worldNode.Value.Value))
						map.RuleDefinitions.Nodes.Remove(worldNode);
				}

				return;
			}

			var node = FindNode(true);
			node.Value.Nodes.Clear();
			if (roads.Count > 0)
				node.Value.Nodes.Add(new MiniYamlNode("Cells", Join(roads)));

			if (wideRoads.Count > 0)
				node.Value.Nodes.Add(new MiniYamlNode("WideCells", Join(wideRoads)));
		}

		/// <summary>Sets the road kind of the cells (None removes the road), redraws them and the cells around them, and stores the result in the map.</summary>
		public void Set(IEnumerable<CPos> cells, RoadKind kind)
		{
			if (kind == RoadKind.Wide && !wideEnabled)
				kind = RoadKind.Narrow;

			var changed = new List<CPos>();
			foreach (var c in cells)
			{
				if (!map.Tiles.Contains(c) || KindAt(c) == kind)
					continue;

				// Roads are never laid on blocked ground (water, cliffs); erasing is always allowed
				if (kind != RoadKind.None && Blocked(c))
					continue;

				roads.Remove(c);
				wideRoads.Remove(c);
				if (kind == RoadKind.Narrow)
					roads.Add(c);
				else if (kind == RoadKind.Wide)
					wideRoads.Add(c);

				changed.Add(c);
			}

			if (changed.Count == 0)
				return;

			var redraw = new HashSet<CPos>();
			foreach (var c in changed)
				for (var dy = -2; dy <= 2; dy++)
					for (var dx = -2; dx <= 2; dx++)
						redraw.Add(c + new CVec(dx, dy));

			foreach (var c in redraw)
				Refresh(c);

			Save();
		}

		bool Blocked(CPos cell)
		{
			var terrain = map.GetTerrainInfo(cell).Type;
			return info.BlockedTerrain.Contains(terrain);
		}

		void RefreshAround(CPos cell)
		{
			for (var dy = -2; dy <= 2; dy++)
				for (var dx = -2; dx <= 2; dx++)
					Refresh(cell + new CVec(dx, dy));
		}

		// A cell is part of a wide road when a wide road's middle cell is on or beside it
		bool Covered(CPos cell)
		{
			if (wideRoads.Count == 0 || !map.Tiles.Contains(cell) || Blocked(cell))
				return false;

			for (var dy = -1; dy <= 1; dy++)
				for (var dx = -1; dx <= 1; dx++)
					if (wideRoads.Contains(cell + new CVec(dx, dy)))
						return true;

			return false;
		}

		static readonly CVec[] Sides = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };

		int Mask(HashSet<CPos> set, CPos cell)
		{
			var mask = 0;
			for (var i = 0; i < 4; i++)
				if (set.Contains(cell + Sides[i]))
					mask |= 1 << i;

			return mask;
		}

		void Refresh(CPos cell)
		{
			if (!enabled || spriteLayer == null || !map.Tiles.Contains(cell))
				return;

			if (Blocked(cell))
			{
				spriteLayer.Clear(cell);
				return;
			}

			// Ramp types 1 to 20 have road tiles of their own; the type of a cell is set from its ground tile
			int ramp = map.Ramp[cell];
			int id;

			if (wideEnabled && wideRoads.Contains(cell))
			{
				id = info.WideCenterTemplate + ramp * 16 + Mask(wideRoads, cell);
			}
			else if (wideEnabled && Covered(cell))
			{
				// Which sides border the wide road, and which inner corners need a notch in the kerb
				int sides = 0;
				for (var i = 0; i < 4; i++)
					if (!Covered(cell + Sides[i]))
						sides |= 1 << i;

				int notches = 0;
				var corners = new[] { new CVec(-1, -1), new CVec(1, -1), new CVec(1, 1), new CVec(-1, 1) };
				var cornerSides = new[] { 1 | 8, 1 | 2, 2 | 4, 4 | 8 };
				for (var i = 0; i < 4; i++)
					if ((sides & cornerSides[i]) == 0 && !Covered(cell + corners[i]))
						notches |= 1 << i;

				id = info.WideSideTemplate + ramp * 256 + sides * 16 + notches;
			}
			else if (roads.Contains(cell))
			{
				id = ramp == 0 ? info.FlatTemplate + Mask(roads, cell) : info.RampTemplate + (ramp - 1) * 16 + Mask(roads, cell);
			}
			else
			{
				spriteLayer.Clear(cell);
				return;
			}

			var sprite = terrainRenderer.TileSprite(new TerrainTile((ushort)id, 0));
			spriteLayer.Update(cell, sprite, palette);
		}

		void IRenderOverlay.Render(WorldRenderer wr)
		{
			spriteLayer?.Draw(wr.Viewport);
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			if (disposed)
				return;

			if (enabled)
				map.Tiles.CellEntryChanged -= Refresh;

			spriteLayer?.Dispose();
			disposed = true;
		}
	}
}
