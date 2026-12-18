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
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.EditorWorld)]
	[Desc("Describes the cliff and ramp templates the map editor's elevation tools place for one tileset. Attach to EditorWorld.",
		"Cliff faces are not tiles: the CliffFaceRenderer world trait draws them from the cell heights. A cliff is a height difference",
		"between neighbouring cells that is a multiple of CliffSteps; any other difference is smoothed into a slope of ramps.",
		"A cell that is a cliff-height above any of its four neighbours gets the flat, impassable Rim tile.",
		"Ramps are the 20 plain ramp tiles, the flat cell lifted by the ramp's corner heights.")]
	public class EditorElevationRuleInfo : TraitInfo
	{
		[Desc("Only applies to maps using this tileset id. Leave empty to apply to every tileset.")]
		public readonly string Tileset = "";

		[Desc("Template id of the plain, flat tile used where there is no cliff.")]
		public readonly ushort Base = 0;

		[Desc("Template id of the flat impassable tile used on the high cells along a cliff.")]
		public readonly ushort Rim = 0;

		[Desc("Template id of an alternate rim tile. It works exactly like Rim, but the CliffFaceRenderer draws the cliff faces below it with its",
			"alternate textures, so painting this tile over a rim cell changes how the cliff under it looks. 65535 means the tileset has none.")]
		public readonly ushort AltRim = ushort.MaxValue;

		[Desc("Template id of the first of the 20 ramp tiles (ramp type 1). Ramp type n is RampSet + n - 1.")]
		public readonly ushort RampSet = 0;

		[Desc("Cliffs come in multiples of this many height steps. A difference of one step between neighbouring cells is a slope,",
			"and any other difference that isn't a multiple of this is smoothed into a stepped slope by the height brushes.")]
		public readonly int CliffSteps = 5;

		[Desc("Ramp tiles for the other terrains: the template id of a plain terrain tile, and the id of the first of its 20 ramp tiles (ramp type 1).",
			"The elevation tools keep the terrain of the cell they put a ramp on, and painting a terrain over a ramp swaps in that terrain's ramp of the same shape.",
			"Terrains that are not listed here use the grass ramps (RampSet).")]
		public readonly Dictionary<ushort, ushort> RampVariants = new();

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

		static readonly (int X, int Y)[] Diagonals = { (-1, -1), (1, -1), (1, 1), (-1, 1) };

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

			foreach (var first in rule.RampVariants.Values)
				if (template >= first && template < first + RampTypes)
					return true;

			return false;
		}

		// The ramp type (1 to 20) of a ramp tile, in whichever terrain it is
		static int RampType(EditorElevationRuleInfo rule, ushort template)
		{
			if (template >= rule.RampSet && template < rule.RampSet + RampTypes)
				return template - rule.RampSet + 1;

			foreach (var first in rule.RampVariants.Values)
				if (template >= first && template < first + RampTypes)
					return template - first + 1;

			return 0;
		}

		// The ramp of a type in a terrain, given the template id of that terrain's plain tile. Terrains without ramps of their own use grass ramps.
		static ushort RampTile(EditorElevationRuleInfo rule, int type, ushort terrain)
		{
			if (terrain != rule.Base && rule.RampVariants.TryGetValue(terrain, out var first))
				return (ushort)(first + type - 1);

			return (ushort)(rule.RampSet + type - 1);
		}

		// The plain terrain template a tile belongs to: the terrain a ramp is made of, the grass the rim stands for, or the tile itself
		public static ushort PlainTerrain(EditorElevationRuleInfo rule, ushort template)
		{
			if (template >= rule.RampSet && template < rule.RampSet + RampTypes)
				return rule.Base;

			foreach (var kv in rule.RampVariants)
				if (template >= kv.Value && template < kv.Value + RampTypes)
					return kv.Key;

			return template == rule.Rim || template == rule.AltRim ? rule.Base : template;
		}

		// Tiles the tools may turn into a ramp: plain ground that has a ramp of its own, and the rim
		static bool CanBecomeRamp(EditorElevationRuleInfo rule, ushort template)
		{
			return template == rule.Base || template == rule.Rim || template == rule.AltRim || rule.RampVariants.ContainsKey(template);
		}

		public static bool IsCliffTile(EditorElevationRuleInfo rule, ushort template)
		{
			return template == rule.Rim || template == rule.AltRim;
		}

		/// <summary>
		/// The tile variant to give a cell that is set to a template by the tools: a template with several interchangeable
		/// pictures (PickAny) gets one picked from the cell position, so repainted ground is not all the same picture. Any
		/// other template has only variant 0.
		/// </summary>
		public static byte VariantIndex(Map map, ushort template, CPos cell)
		{
			if (map.Rules.TerrainInfo is ITemplatedTerrainInfo info && info.Templates.TryGetValue(template, out var t) && t.PickAny && t.TilesCount > 1)
			{
				unchecked
				{
					var hash = (cell.X * 73856093) ^ (cell.Y * 19349663);
					return (byte)((hash & 0x7fffffff) % t.TilesCount);
				}
			}

			return 0;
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
		/// beside them any more); ramps of other shapes are left alone. With autoRamps, plain and rim cells that have a
		/// neighbour one step higher get a ramp too, so a smoothed hill is ramped without the Smoother. A ramp is made in
		/// the terrain of the cell it goes on where the rule has ramps for that terrain. Cells that hold some other
		/// terrain are only replaced where a cliff is needed.
		/// </summary>
		public static List<(CPos Cell, ushort Template)> CliffFixups(World world, IEnumerable<CPos> changed, bool autoRamps = false)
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
				var managed = IsManagedRamp(rule, current);
				if (!managed && !(autoRamps && CanBecomeRamp(rule, current)))
					continue;

				var fit = RampFor(world, rule, c);
				if (fit == null && !managed)
					continue;

				// A ramp that is no longer needed goes back to the plain ground it was made of
				var target = fit ?? PlainTerrain(rule, current);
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
				if (dE >= 2 || dS >= 2 || dW >= 2 || dN >= 2)
					target = current == rule.AltRim ? current : EditorBrushOptions.AltCliffs && rule.AltRim != ushort.MaxValue ? rule.AltRim : rule.Rim;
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
		/// Makes the heights around the changed cells follow the cliff rule: two neighbouring cells differ by nothing, by one
		/// step (a slope), or by a multiple of the rule's CliffSteps (a cliff). Where they differ by anything else, the
		/// lower cell is raised, which grows a stepped skirt of one-step slopes around the feature, and the new cells are
		/// checked in turn. A cell that would sit in a one-cell valley, which no ramp shape can fit, is raised too, and so is
		/// a cell on a diagonal slope: one whose diagonal neighbour is two steps higher with both cells between them one
		/// step higher. Its corner would stop one step short of the corner the other three cells share, which shows as
		/// a sliver of cliff face. Raising it until the ground is flat is what makes the slope close up cleanly.
		/// Heights only ever go up, so this always ends. Returns the new heights of the cells that changed.
		/// </summary>
		public static List<(CPos Cell, byte Height)> SmoothHeights(World world, IEnumerable<CPos> changed)
		{
			var result = new List<(CPos, byte)>();
			var map = world.Map;
			var rule = ActiveRule(world);
			if (rule == null || rule.CliffSteps < 2)
				return result;

			var step = rule.CliffSteps;
			var max = (int)map.Grid.MaximumTerrainHeight;
			var heights = new Dictionary<CPos, int>();
			int HeightAt(CPos c) => heights.TryGetValue(c, out var v) ? v : map.Height[c];

			var queue = new Queue<CPos>();
			var queued = new HashSet<CPos>();
			void Enqueue(CPos c)
			{
				if (map.Height.Contains(c) && queued.Add(c))
					queue.Enqueue(c);
			}

			foreach (var c in changed)
			{
				Enqueue(c);
				foreach (var r in Ring)
					Enqueue(c + r);
			}

			bool Up(CPos origin, int h, int dx, int dy)
			{
				var n = new CPos(origin.X + dx, origin.Y + dy);
				return map.Height.Contains(n) && HeightAt(n) == h + 1;
			}

			var budget = 200000;
			while (queue.Count > 0 && budget-- > 0)
			{
				var c = queue.Dequeue();
				queued.Remove(c);

				var start = HeightAt(c);
				var h = start;
				var settled = false;
				while (!settled)
				{
					settled = true;
					foreach (var d in Neighbours)
					{
						var n = c + d;
						if (!map.Height.Contains(n))
							continue;

						var diff = HeightAt(n) - h;
						if (diff <= 1 || diff % step == 0)
							continue;

						// Keep the cliff part of the difference and smooth the rest, starting from this cell
						var need = diff < step ? HeightAt(n) - 1 : HeightAt(n) - step * (diff / step);
						if (need > h)
						{
							h = need;
							settled = false;
						}
					}

					// A cell with a higher neighbour on opposite sides has all four corners raised, which no ramp can do
					if (settled && h < max)
					{
						var n0 = Up(c, h, 0, -1);
						var e0 = Up(c, h, 1, 0);
						var s0 = Up(c, h, 0, 1);
						var w0 = Up(c, h, -1, 0);
						var top = n0 || w0 || Up(c, h, -1, -1);
						var right = n0 || e0 || Up(c, h, 1, -1);
						var bottom = e0 || s0 || Up(c, h, 1, 1);
						var left = s0 || w0 || Up(c, h, -1, 1);
						if (top && right && bottom && left)
						{
							h++;
							settled = false;
						}
					}

					// A diagonal neighbour two steps up, with both cells between the two one step up, leaves this cell a step short
					if (settled && h < max)
					{
						foreach (var (ox, oy) in Diagonals)
						{
							var diagonal = new CPos(c.X + ox, c.Y + oy);
							if (map.Height.Contains(diagonal) && HeightAt(diagonal) == h + 2 && Up(c, h, ox, 0) && Up(c, h, 0, oy))
							{
								h++;
								settled = false;
								break;
							}
						}
					}
				}

				if (h != start)
				{
					heights[c] = h;
					foreach (var r in Ring)
						Enqueue(c + r);
				}
			}

			foreach (var kv in heights)
				if (kv.Value != map.Height[kv.Key])
					result.Add((kv.Key, (byte)kv.Value));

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
		/// The ramp tile that joins this cell to the neighbours exactly one step higher than it, or null if no ramp shape fits.
		/// A neighbour raises the two corners of this cell that it touches. A ramp above a lower cell to its east or south is
		/// fine: the CliffFaceRenderer draws the face below it.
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
			return RampByCorners.TryGetValue(key, out var type) ? RampTile(rule, type, PlainTerrain(rule, map.Tiles[cell].Type)) : null;
		}

		/// <summary>
		/// Returns a function that says which tile a painted terrain becomes on a cell that holds a ramp: the ramp of the same
		/// shape in the painted terrain, so painting dirt over a grass ramp gives a dirt ramp. The function returns null where
		/// the painted tile should simply go down as it is. The function itself is null if the tileset has no ramp variants.
		/// </summary>
		public static Func<ushort, ushort, ushort?> RampRepainter(World world)
		{
			var rule = ActiveRule(world);
			if (rule == null || rule.RampVariants.Count == 0)
				return null;

			// Edge variants count as the terrain they belong to, so painting an edge tile gives that terrain's ramp
			var terrainOf = EditorAutoTiler.TerrainResolver(world, true);
			return (current, painted) =>
			{
				if (!IsRamp(rule, current) || IsRamp(rule, painted))
					return null;

				var terrain = terrainOf(painted);
				if (terrain != rule.Base && !rule.RampVariants.ContainsKey(terrain))
					return null;

				return RampTile(rule, RampType(rule, current), terrain);
			};
		}

		/// <summary>What the Ramp tool worked out for a drag from one cell to another.</summary>
		public sealed class RampPlan
		{
			/// <summary>The cells to raise and the height each gets. Empty if there is a problem.</summary>
			public readonly List<(CPos Cell, byte Height)> Heights = new();

			/// <summary>How many steps the ramp climbs.</summary>
			public int Rise;

			/// <summary>Why no ramp can be built, or null.</summary>
			public string Problem;
		}

		/// <summary>
		/// Plans a ramp between the two ends of a line. centre is the cells along the line, from where the drag started to where
		/// it ended, and corridor is every cell the ramp may occupy (the line swept by the brush). The ramp climbs one step per
		/// cell from the low end, and ends where the ground first reaches the height of the high end, so a ramp onto a plateau
		/// stops at its edge, and the cliff either side of it stays. It only ever raises cells, and it touches nothing outside
		/// the corridor: the ramp has walls at its sides instead of smoothing into the land around it. How far a step is is
		/// measured so that no two neighbouring cells, diagonals included, differ by more than a step, which any direction allows.
		/// </summary>
		public static RampPlan PlanRamp(World world, IReadOnlyList<CPos> centre, IEnumerable<CPos> corridor)
		{
			var plan = new RampPlan();
			var map = world.Map;
			if (centre.Count < 2)
			{
				plan.Problem = "Drag from one point to another to build a ramp between them.";
				return plan;
			}

			var first = centre[0];
			var last = centre[centre.Count - 1];
			if (!map.Height.Contains(first) || !map.Height.Contains(last))
			{
				plan.Problem = "Both ends of a ramp have to be on the map.";
				return plan;
			}

			int hFirst = map.Height[first];
			int hLast = map.Height[last];
			if (hFirst == hLast)
			{
				plan.Problem = "Both ends are at the same height, so there is nothing to ramp.";
				return plan;
			}

			var ascending = hFirst < hLast;
			var low = ascending ? first : last;
			var high = ascending ? last : first;
			var hLow = Math.Min(hFirst, hLast);
			var hHigh = Math.Max(hFirst, hLast);
			var rise = hHigh - hLow;
			plan.Rise = rise;

			var dx = high.X - low.X;
			var dy = high.Y - low.Y;
			var norm = Math.Abs(dx) + Math.Abs(dy);
			double Along(CPos c) => ((c.X - low.X) * dx + (c.Y - low.Y) * dy) / (double)norm;

			// Walk up from the low end to where the ground first reaches the height of the high end: the ramp ends there
			var meet = Along(high);
			for (var i = 0; i < centre.Count; i++)
			{
				var c = ascending ? centre[i] : centre[centre.Count - 1 - i];
				if (map.Height.Contains(c) && map.Height[c] >= hHigh)
				{
					meet = Along(c);
					break;
				}
			}

			if (meet + 0.5 < rise)
			{
				plan.Problem = $"Too short: a rise of {rise} steps needs {rise} cells of run, and the high ground starts {Math.Round(meet)} cells from the low end. Start further back.";
				return plan;
			}

			foreach (var c in corridor)
			{
				if (!map.Height.Contains(c))
					continue;

				var p = (int)Math.Floor(hHigh - (meet - Along(c)) + 0.5);
				if (p <= hLow || p >= hHigh)
					continue;

				if (p > map.Height[c])
					plan.Heights.Add((c, (byte)p));
			}

			if (plan.Heights.Count == 0)
				plan.Problem = rise == 1
					? "A rise of one step needs no ramp: the Smoother makes one-step slopes."
					: "Nothing to build: the ground along that line is already as high as the ramp would be.";

			return plan;
		}
	}
}
