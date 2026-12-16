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
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.EditorWorld)]
	[Desc("Describes the cliff and ramp templates the map editor's elevation tools place for one tileset. Attach to EditorWorld.",
		"A cell that is higher than its x+1 neighbour by dE steps and than its y+1 neighbour by dS steps gets the tile",
		"WallSet + dE * (MaxDiff + 1) + dS, which draws the two cliff faces the camera can see. A cell that is only higher",
		"than its x-1 or y-1 neighbour gets the impassable Rim tile, so the cliff blocks movement on the high side too.")]
	public class EditorElevationRuleInfo : TraitInfo
	{
		[Desc("Only applies to maps using this tileset id. Leave empty to apply to every tileset.")]
		public readonly string Tileset = "";

		[Desc("Template id of the plain, flat tile used where there is no cliff.")]
		public readonly ushort Base = 0;

		[Desc("Template id of the flat impassable tile used on the hidden side of a cliff.")]
		public readonly ushort Rim = 0;

		[Desc("Template id of the first cliff wall tile (the one for dE = 0, dS = 1).")]
		public readonly ushort WallSet = 0;

		[Desc("Tallest cliff, in height steps, that the wall set can draw.")]
		public readonly int MaxDiff = 8;

		[Desc("Template id of the first of the 20 ramp tiles (ramp type 1). Ramp type n is RampSet + n - 1.")]
		public readonly ushort RampSet = 0;

		[Desc("Template id of the first ramp tile that also has cliff faces for a lower cell to the east and/or south, or 0 if the tileset has none. " +
			"Ramp type n with a drop of dE cells to the east and dS cells to the south is RampDropSet + (dE * (MaxRampDrop + 1) + dS - 1) * 20 + n - 1.")]
		public readonly ushort RampDropSet = 0;

		[Desc("Largest drop, in height steps, that the RampDropSet tiles cover on each side.")]
		public readonly int MaxRampDrop = 2;

		public override object Create(ActorInitializer init) { return new EditorElevationRule(this); }
	}

	public class EditorElevationRule
	{
		public readonly EditorElevationRuleInfo Info;

		public EditorElevationRule(EditorElevationRuleInfo info)
		{
			Info = info;
		}
	}

	public static class EditorElevation
	{
		const int RampTypes = 20;

		static readonly CVec North = new(0, -1);
		static readonly CVec East = new(1, 0);
		static readonly CVec South = new(0, 1);
		static readonly CVec West = new(-1, 0);
		static readonly CVec[] Neighbours = { North, East, South, West };

		static readonly CVec[] Ring =
		{
			new(-1, -1), new(0, -1), new(1, -1), new(-1, 0), new(1, 0), new(-1, 1), new(0, 1), new(1, 1),
		};

		// Corner heights (top, right, bottom, left) in steps for ramp types 1-20, matching the engine's ramp table
		static readonly int[][] RampCorners =
		{
			new[] { 0, 1, 1, 0 }, new[] { 0, 0, 1, 1 }, new[] { 1, 0, 0, 1 }, new[] { 1, 1, 0, 0 },
			new[] { 0, 0, 1, 0 }, new[] { 0, 0, 0, 1 }, new[] { 1, 0, 0, 0 }, new[] { 0, 1, 0, 0 },
			new[] { 0, 1, 1, 1 }, new[] { 1, 0, 1, 1 }, new[] { 1, 1, 0, 1 }, new[] { 1, 1, 1, 0 },
			new[] { 0, 1, 2, 1 }, new[] { 1, 0, 1, 2 }, new[] { 2, 1, 0, 1 }, new[] { 1, 2, 1, 0 },
			new[] { 0, 1, 0, 1 }, new[] { 1, 0, 1, 0 }, new[] { 0, 1, 0, 1 }, new[] { 1, 0, 1, 0 },
		};

		// Which corners (top, right, bottom, left) a ramp type raises by one step: bit 0 = top, 1 = right, 2 = bottom, 3 = left
		static readonly Dictionary<int, int> RampByCorners = new()
		{
			{ 0b0110, 1 }, { 0b1100, 2 }, { 0b1001, 3 }, { 0b0011, 4 },
			{ 0b0100, 5 }, { 0b1000, 6 }, { 0b0001, 7 }, { 0b0010, 8 },
			{ 0b1110, 9 }, { 0b1101, 10 }, { 0b1011, 11 }, { 0b0111, 12 },
			{ 0b1010, 17 }, { 0b0101, 18 },
		};

		public static EditorElevationRuleInfo ActiveRule(World world)
		{
			var tileset = world.Map.Tileset;
			return world.WorldActor.TraitsImplementing<EditorElevationRule>()
				.Select(r => r.Info)
				.FirstOrDefault(i => string.IsNullOrEmpty(i.Tileset) || string.Equals(i.Tileset, tileset, StringComparison.OrdinalIgnoreCase));
		}

		public static bool IsRamp(EditorElevationRuleInfo rule, ushort template)
		{
			if (template >= rule.RampSet && template < rule.RampSet + RampTypes)
				return true;

			return rule.RampDropSet != 0 && template >= rule.RampDropSet && template < rule.RampDropSet + DropVariants(rule) * RampTypes;
		}

		static int DropVariants(EditorElevationRuleInfo rule)
		{
			var span = rule.MaxRampDrop + 1;
			return span * span - 1;
		}

		// The ramp type (1 to 20) of a ramp tile, whether or not it has cliff faces
		static int RampType(EditorElevationRuleInfo rule, ushort template)
		{
			if (template >= rule.RampSet && template < rule.RampSet + RampTypes)
				return template - rule.RampSet + 1;

			return (template - rule.RampDropSet) % RampTypes + 1;
		}

		static ushort RampTile(EditorElevationRuleInfo rule, int type, int dE, int dS)
		{
			if (dE == 0 && dS == 0)
				return (ushort)(rule.RampSet + type - 1);

			return (ushort)(rule.RampDropSet + (dE * (rule.MaxRampDrop + 1) + dS - 1) * RampTypes + type - 1);
		}

		public static bool IsCliffTile(EditorElevationRuleInfo rule, ushort template)
		{
			var span = rule.MaxDiff + 1;
			return template == rule.Rim || (template >= rule.WallSet && template < rule.WallSet + span * span);
		}

		// The drop from a cell to its neighbour in a direction. A ramp only counts as the way through the cliff if it
		// really rises to the height of the cell along the edge they share; a ramp that doesn't leaves the cliff in place.
		static int Drop(Map map, EditorElevationRuleInfo rule, Func<CPos, ushort> tileAt, CPos cell, byte height, CVec direction)
		{
			var n = cell + direction;
			if (!map.Height.Contains(n))
				return 0;

			var drop = Math.Max(0, height - map.Height[n]);
			var t = tileAt(n);
			if (drop > 0 && IsRamp(rule, t))
			{
				// The edge of the ramp cell that touches this cell, as indexes into (top, right, bottom, left)
				int a, b;
				if (direction == East)
				{
					a = 0;
					b = 3;
				}
				else if (direction == South)
				{
					a = 0;
					b = 1;
				}
				else if (direction == West)
				{
					a = 1;
					b = 2;
				}
				else
				{
					a = 2;
					b = 3;
				}

				var corners = RampCorners[RampType(rule, t) - 1];
				if (corners[a] >= drop && corners[b] >= drop)
					return 0;
			}

			return drop;
		}

		static bool IsManagedRamp(EditorElevationRuleInfo rule, ushort template)
		{
			if (!IsRamp(rule, template))
				return false;

			var type = RampType(rule, template);
			foreach (var v in RampByCorners.Values)
				if (v == type)
					return true;

			return false;
		}

		/// <summary>
		/// Works out which cells around the changed ones need a different cliff or ramp tile, from the heights currently on
		/// the map. Ramps the tools placed are re-fitted to the heights around them (and flattened if nothing is higher
		/// beside them any more); ramps of other shapes are left alone. Cells that hold some other terrain are only
		/// replaced where a cliff is needed.
		/// </summary>
		public static List<(CPos Cell, ushort Template)> CliffFixups(World world, IEnumerable<CPos> changed)
		{
			var map = world.Map;
			var rule = ActiveRule(world);
			if (rule == null)
				return new List<(CPos, ushort)>();

			// Tiles as they will be once these fixups are applied, so later steps see earlier ones
			var pending = new Dictionary<CPos, ushort>();
			ushort TileAt(CPos c) => pending.TryGetValue(c, out var t) ? t : map.Tiles[c].Type;

			// A ramp depends on the cells around it, diagonals included
			var around = new HashSet<CPos>();
			foreach (var c in changed)
			{
				around.Add(c);
				foreach (var r in Ring)
					around.Add(c + r);
			}

			// Step 1: re-fit ramps to the heights around them
			foreach (var c in around)
			{
				if (!map.Tiles.Contains(c))
					continue;

				var current = map.Tiles[c].Type;
				if (!IsManagedRamp(rule, current))
					continue;

				var fit = RampFor(world, rule, c);
				var target = fit ?? rule.Base;
				if (target != current)
					pending[c] = target;
			}

			// Step 2: cliffs, for those cells and for the neighbours of any ramp that changed, since walls depend on ramps
			var cells = new HashSet<CPos>();
			foreach (var c in around)
			{
				cells.Add(c);
				foreach (var n in Neighbours)
					cells.Add(c + n);
			}

			foreach (var c in pending.Keys.ToList())
				foreach (var n in Neighbours)
					cells.Add(c + n);

			var span = rule.MaxDiff + 1;
			foreach (var c in cells)
			{
				if (!map.Tiles.Contains(c))
					continue;

				var current = TileAt(c);
				if (IsRamp(rule, current))
					continue;

				var h = map.Height[c];
				var dE = Drop(map, rule, TileAt, c, h, East);
				var dS = Drop(map, rule, TileAt, c, h, South);
				var dW = Drop(map, rule, TileAt, c, h, West);
				var dN = Drop(map, rule, TileAt, c, h, North);

				ushort target;
				if (dE > 0 || dS > 0)
					target = (ushort)(rule.WallSet + Math.Min(dE, rule.MaxDiff) * span + Math.Min(dS, rule.MaxDiff));
				else if (dW > 0 || dN > 0)
					target = rule.Rim;
				else if (IsCliffTile(rule, current))
					target = rule.Base;
				else
					target = current;

				if (target != current)
					pending[c] = target;
			}

			var result = new List<(CPos, ushort)>();
			foreach (var kv in pending)
				if (map.Tiles[kv.Key].Type != kv.Value)
					result.Add((kv.Key, kv.Value));

			return result;
		}

		/// <summary>
		/// For a cell on top of a cliff, the lower neighbour exactly one step down that a ramp could go on (south and east
		/// first, since those are the faces the camera sees), or null if there isn't one.
		/// </summary>
		public static CPos? RampCellBeyond(World world, EditorElevationRuleInfo rule, CPos cell)
		{
			var map = world.Map;
			if (!map.Height.Contains(cell))
				return null;

			var h = map.Height[cell];
			foreach (var dir in new[] { South, East, West, North })
			{
				var n = cell + dir;
				if (map.Height.Contains(n) && map.Height[n] + 1 == h && RampFor(world, rule, n) != null)
					return n;
			}

			return null;
		}

		/// <summary>
		/// The ramp tile that joins this cell to the neighbours exactly one step higher than it, or null if no ramp shape fits
		/// (or the cell is more than MaxRampDrop higher than its east or south neighbour, or the tileset has no ramps with cliff faces).
		/// Where the cell is higher than its east or south neighbour, a ramp variant that has its own cliff faces is used.
		/// A neighbour raises the two corners of this cell that it touches.
		/// </summary>
		public static ushort? RampFor(World world, EditorElevationRuleInfo rule, CPos cell)
		{
			var map = world.Map;
			if (!map.Height.Contains(cell))
				return null;

			var h = map.Height[cell];

			// A plain ramp tile has no cliff face, so above a lower cell on a side the camera sees it needs a variant that has one
			var east = cell + East;
			var south = cell + South;
			var dE = map.Height.Contains(east) ? Math.Max(0, h - map.Height[east]) : 0;
			var dS = map.Height.Contains(south) ? Math.Max(0, h - map.Height[south]) : 0;
			if ((dE > 0 || dS > 0) && (rule.RampDropSet == 0 || dE > rule.MaxRampDrop || dS > rule.MaxRampDrop))
				return null;

			bool Up(int dx, int dy)
			{
				var n = new CPos(cell.X + dx, cell.Y + dy);
				return map.Height.Contains(n) && map.Height[n] == h + 1;
			}

			var n0 = Up(0, -1);
			var e0 = Up(1, 0);
			var s0 = Up(0, 1);
			var w0 = Up(-1, 0);

			var top = n0 || w0 || Up(-1, -1);
			var right = n0 || e0 || Up(1, -1);
			var bottom = e0 || s0 || Up(1, 1);
			var left = s0 || w0 || Up(-1, 1);

			var key = (top ? 1 : 0) | (right ? 2 : 0) | (bottom ? 4 : 0) | (left ? 8 : 0);
			return RampByCorners.TryGetValue(key, out var type) ? RampTile(rule, type, dE, dS) : null;
		}
	}
}
