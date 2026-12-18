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

		[Desc("Terrain types that never show a road.")]
		public readonly string[] BlockedTerrain = { "Cliff" };

		[Desc("The road cells, as x:y pairs separated by spaces. Written by the map editor.")]
		public readonly string Cells = "";

		public override object Create(ActorInitializer init) { return new RoadLayer(init.Self, this); }
	}

	public class RoadLayer : IWorldLoaded, IRenderOverlay, INotifyActorDisposing
	{
		const string WorldKey = "World";
		const string TraitName = "RoadLayer";

		readonly RoadLayerInfo info;
		readonly World world;
		readonly Map map;
		readonly HashSet<CPos> roads = new();

		WorldRenderer worldRenderer;
		ITiledTerrainRenderer terrainRenderer;
		TerrainSpriteLayer spriteLayer;
		PaletteReference palette;
		bool enabled;
		bool disposed;

		public RoadLayer(Actor self, RoadLayerInfo info)
		{
			this.info = info;
			world = self.World;
			map = world.Map;
		}

		public bool Enabled => enabled;

		public bool Contains(CPos cell) { return roads.Contains(cell); }

		void IWorldLoaded.WorldLoaded(World w, WorldRenderer wr)
		{
			worldRenderer = wr;
			terrainRenderer = w.WorldActor.TraitOrDefault<ITiledTerrainRenderer>();
			var terrainInfo = map.Rules.TerrainInfo as ITemplatedTerrainInfo;

			// A tileset without the road templates simply has no roads
			enabled = terrainRenderer != null && terrainInfo != null && terrainInfo.Templates.ContainsKey(info.FlatTemplate);
			if (!enabled)
				return;

			var paletteName = (terrainInfo as DefaultTerrain)?.Palette ?? TileSet.TerrainPaletteInternalName;
			palette = wr.Palette(paletteName);

			var first = terrainRenderer.TileSprite(new TerrainTile(info.FlatTemplate, 0));
			var empty = new Sprite(first.Sheet, Rectangle.Empty, TextureChannel.Alpha);
			spriteLayer = new TerrainSpriteLayer(w, wr, empty, first.BlendMode, w.Type != WorldType.Editor);

			// The editor world has no rules of its own for the map's roads, so it reads them from the map
			Parse(w.Type == WorldType.Editor ? ReadFromMap() : info.Cells);

			foreach (var cell in roads)
				Refresh(cell);

			map.Tiles.CellEntryChanged += Refresh;
		}

		void Parse(string text)
		{
			roads.Clear();
			if (string.IsNullOrWhiteSpace(text))
				return;

			foreach (var token in text.Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
			{
				var parts = token.Split(':');
				if (parts.Length == 2
					&& int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
					&& int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)
					&& map.Tiles.Contains(new CPos(x, y)))
					roads.Add(new CPos(x, y));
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

		string ReadFromMap()
		{
			var node = FindNode(false);
			var cells = node?.Value.Nodes.FirstOrDefault(n => n.Key == "Cells");
			return cells?.Value.Value ?? "";
		}

		// Writes the road cells into the map's rules so they are saved with it
		void Save()
		{
			if (roads.Count == 0)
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

			var sb = new StringBuilder();
			foreach (var c in roads.OrderBy(c => c.Y).ThenBy(c => c.X))
			{
				if (sb.Length > 0)
					sb.Append(' ');

				sb.Append(c.X.ToString(CultureInfo.InvariantCulture)).Append(':').Append(c.Y.ToString(CultureInfo.InvariantCulture));
			}

			var node = FindNode(true);
			node.Value.Nodes.Clear();
			node.Value.Nodes.Add(new MiniYamlNode("Cells", sb.ToString()));
		}

		/// <summary>Adds or removes road cells, redraws them and their neighbours, and stores the result in the map.</summary>
		public void Set(IEnumerable<CPos> cells, bool present)
		{
			var changed = new List<CPos>();
			foreach (var c in cells)
			{
				if (!map.Tiles.Contains(c))
					continue;

				if (present ? roads.Add(c) : roads.Remove(c))
					changed.Add(c);
			}

			if (changed.Count == 0)
				return;

			var redraw = new HashSet<CPos>();
			foreach (var c in changed)
			{
				redraw.Add(c);
				redraw.Add(c + new CVec(0, -1));
				redraw.Add(c + new CVec(1, 0));
				redraw.Add(c + new CVec(0, 1));
				redraw.Add(c + new CVec(-1, 0));
			}

			foreach (var c in redraw)
				Refresh(c);

			Save();
		}

		bool Blocked(CPos cell)
		{
			var terrain = map.GetTerrainInfo(cell).Type;
			return info.BlockedTerrain.Contains(terrain);
		}

		void Refresh(CPos cell)
		{
			if (!enabled || spriteLayer == null || !map.Tiles.Contains(cell))
				return;

			if (!roads.Contains(cell) || Blocked(cell))
			{
				spriteLayer.Clear(cell);
				return;
			}

			var mask = 0;
			if (roads.Contains(cell + new CVec(0, -1)))
				mask |= 1;

			if (roads.Contains(cell + new CVec(1, 0)))
				mask |= 2;

			if (roads.Contains(cell + new CVec(0, 1)))
				mask |= 4;

			if (roads.Contains(cell + new CVec(-1, 0)))
				mask |= 8;

			// Ramp types 1 to 20 have a road tile of their own; the type of a cell is set from its ground tile
			var ramp = map.Ramp[cell];
			var id = ramp == 0 ? info.FlatTemplate + mask : info.RampTemplate + (ramp - 1) * 16 + mask;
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
