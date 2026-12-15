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
	[Desc("Describes one automatic edge set for the map editor's tile brush. Attach to EditorWorld; add one per pair of terrains.",
		"Base tiles that touch Other tiles are swapped for EdgeSet + mask, where mask has bit 0 set if the cell at y-1 is Other,",
		"bit 1 for x+1, bit 2 for y+1 and bit 3 for x-1. Rules are tried in the order they are listed.")]
	public class EditorAutoTileRuleInfo : TraitInfo
	{
		[Desc("Only applies to maps using this tileset id. Leave empty to apply to every tileset.")]
		public readonly string Tileset = "";

		[Desc("Template id of the plain tile that gets edges.")]
		public readonly ushort Base = 0;

		[Desc("Template id of the terrain the edges point towards.")]
		public readonly ushort Other = 0;

		[Desc("Template id of the first of the 16 edge variants (variant 0 is not used, the plain tile is).")]
		public readonly ushort EdgeSet = 0;

		public override object Create(ActorInitializer init) { return new EditorAutoTileRule(this); }
	}

	public class EditorAutoTileRule
	{
		public readonly EditorAutoTileRuleInfo Info;

		public EditorAutoTileRule(EditorAutoTileRuleInfo info)
		{
			Info = info;
		}
	}

	public static class EditorAutoTiler
	{
		static readonly CVec[] Neighbours = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };

		static EditorAutoTileRuleInfo[] ActiveRules(World world)
		{
			var map = world.Map;
			return world.WorldActor.TraitsImplementing<EditorAutoTileRule>()
				.Select(r => r.Info)
				.Where(i => string.IsNullOrEmpty(i.Tileset) || string.Equals(i.Tileset, map.Tileset, StringComparison.OrdinalIgnoreCase))
				.ToArray();
		}

		// Template id -> the plain template of its terrain
		static Dictionary<ushort, ushort> BuildFamily(EditorAutoTileRuleInfo[] rules)
		{
			var family = new Dictionary<ushort, ushort>();
			foreach (var r in rules)
			{
				family.TryAdd(r.Base, r.Base);
				for (var m = 1; m < 16; m++)
					family.TryAdd((ushort)(r.EdgeSet + m), r.Base);
			}

			// Terrains that only ever appear as an Other still need to be recognised as neighbours
			foreach (var r in rules)
				family.TryAdd(r.Other, r.Other);

			return family;
		}

		/// <summary>Maps a template id to the plain template of its terrain, so edge variants compare equal to their base.</summary>
		public static Func<ushort, ushort> TerrainResolver(World world)
		{
			var family = BuildFamily(ActiveRules(world));
			return t => family.TryGetValue(t, out var terrain) ? terrain : t;
		}

		/// <summary>
		/// Works out which cells around the changed ones need a different edge tile.
		/// A plain tile and all of its edge variants count as the same terrain, so one pass settles everything.
		/// </summary>
		public static List<(CPos Cell, ushort Template)> Fixups(World world, IEnumerable<CPos> changed)
		{
			var result = new List<(CPos, ushort)>();
			var map = world.Map;

			var rules = ActiveRules(world);
			if (rules.Length == 0)
				return result;

			var family = BuildFamily(rules);

			var candidates = new HashSet<CPos>();
			foreach (var c in changed)
			{
				candidates.Add(c);
				foreach (var n in Neighbours)
					candidates.Add(c + n);
			}

			foreach (var c in candidates)
			{
				if (!map.Tiles.Contains(c))
					continue;

				var current = map.Tiles[c].Type;
				if (!family.TryGetValue(current, out var terrain))
					continue;

				var target = terrain;
				foreach (var r in rules)
				{
					if (r.Base != terrain)
						continue;

					var mask = 0;
					for (var bit = 0; bit < 4; bit++)
					{
						var n = c + Neighbours[bit];
						if (map.Tiles.Contains(n) && family.TryGetValue(map.Tiles[n].Type, out var other) && other == r.Other)
							mask |= 1 << bit;
					}

					if (mask != 0)
					{
						target = (ushort)(r.EdgeSet + mask);
						break;
					}
				}

				if (target != current)
					result.Add((c, target));
			}

			return result;
		}
	}
}
