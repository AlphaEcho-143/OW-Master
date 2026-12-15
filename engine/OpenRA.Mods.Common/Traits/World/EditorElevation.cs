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
			return template >= rule.RampSet && template < rule.RampSet + RampTypes;
		}

		public static bool IsCliffTile(EditorElevationRuleInfo rule, ushort template)
		{
			var span = rule.MaxDiff + 1;
			return template == rule.Rim || (template >= rule.WallSet && template < rule.WallSet + span * span);
		}

		static int Drop(Map map, EditorElevationRuleInfo rule, CPos cell, byte height, CVec direction)
		{
			var n = cell + direction;
			if (!map.Height.Contains(n))
				return 0;

			// A ramp is the way through a cliff, so it never counts as a drop
			if (IsRamp(rule, map.Tiles[n].Type))
				return 0;

			return Math.Max(0, height - map.Height[n]);
		}

		/// <summary>
		/// Works out which cells around the changed ones need a different cliff tile, from the heights currently on the map.
		/// Ramp cells are left alone, and cells that hold some other terrain are only replaced where a cliff is needed.
		/// </summary>
		public static List<(CPos Cell, ushort Template)> CliffFixups(World world, IEnumerable<CPos> changed)
		{
			var result = new List<(CPos, ushort)>();
			var map = world.Map;
			var rule = ActiveRule(world);
			if (rule == null)
				return result;

			var candidates = new HashSet<CPos>();
			foreach (var c in changed)
			{
				candidates.Add(c);
				foreach (var n in Neighbours)
					candidates.Add(c + n);
			}

			var span = rule.MaxDiff + 1;
			foreach (var c in candidates)
			{
				if (!map.Tiles.Contains(c))
					continue;

				var current = map.Tiles[c].Type;
				if (IsRamp(rule, current))
					continue;

				var h = map.Height[c];
				var dE = Drop(map, rule, c, h, East);
				var dS = Drop(map, rule, c, h, South);
				var dW = Drop(map, rule, c, h, West);
				var dN = Drop(map, rule, c, h, North);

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
					result.Add((c, target));
			}

			return result;
		}

		/// <summary>
		/// The ramp tile that joins this cell to the neighbours exactly one step higher than it, or null if no ramp shape fits.
		/// A neighbour raises the two corners of this cell that it touches.
		/// </summary>
		public static ushort? RampFor(World world, EditorElevationRuleInfo rule, CPos cell)
		{
			var map = world.Map;
			if (!map.Height.Contains(cell))
				return null;

			var h = map.Height[cell];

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
			return RampByCorners.TryGetValue(key, out var type) ? (ushort)(rule.RampSet + type - 1) : null;
		}
	}
}
