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

namespace OpenRA.Mods.RA2.Widgets
{
	/// <summary>
	/// Works out which cell each unit of a group should stand in so that they form ranks facing a given direction.
	/// This only runs on the issuing client. The result is sent as ordinary orders that carry the final cells,
	/// so nothing here has to be deterministic across clients.
	/// </summary>
	public static class FormationLayout
	{
		public static List<(Actor Actor, CPos Cell)> Assign(World world, IReadOnlyList<Actor> actors, WPos anchor, WAngle facing, int spacingCells, int maxRankWidth)
		{
			var result = new List<(Actor Actor, CPos Cell)>();
			var count = actors.Count;
			if (count == 0)
				return result;

			var map = world.Map;
			var forward = new WVec(0, -1024, 0).Rotate(WRot.FromYaw(facing));
			var right = new WVec(1024, 0, 0).Rotate(WRot.FromYaw(facing));

			// A wider-than-deep block, rebalanced so the last rank is never nearly empty.
			var columns = Math.Max(1, Math.Min(Math.Max(1, maxRankWidth), (int)Math.Round(Math.Sqrt(count * 1.5))));
			var ranks = (count + columns - 1) / columns;
			columns = (count + ranks - 1) / ranks;

			// The units that are already furthest ahead take the front rank, and within a rank
			// each unit keeps its left to right order, so units cross over as little as possible.
			var ordered = actors
				.OrderByDescending(a => Project(a.CenterPosition - anchor, forward))
				.ThenBy(a => a.ActorID)
				.ToList();

			var spacing = Math.Max(1, spacingCells) * 1024.0;
			var used = new HashSet<CPos>();

			for (var rank = 0; rank < ranks; rank++)
			{
				var row = ordered.Skip(rank * columns).Take(columns)
					.OrderBy(a => Project(a.CenterPosition - anchor, right))
					.ThenBy(a => a.ActorID)
					.ToList();

				for (var i = 0; i < row.Count; i++)
				{
					var lateral = (i - (row.Count - 1) / 2.0) * spacing;
					var back = rank * spacing;
					var x = (right.X * lateral - forward.X * back) / 1024.0;
					var y = (right.Y * lateral - forward.Y * back) / 1024.0;

					var cell = map.Clamp(map.CellContaining(anchor + new WVec((int)Math.Round(x), (int)Math.Round(y), 0)));

					if (!used.Add(cell))
					{
						// Two slots rounded into the same cell: take the nearest cell nobody else has.
						var best = cell;
						var bestDistance = int.MaxValue;
						foreach (var candidate in map.FindTilesInCircle(cell, 3))
						{
							if (used.Contains(candidate))
								continue;

							var distance = (candidate - cell).LengthSquared;
							if (distance < bestDistance)
							{
								best = candidate;
								bestDistance = distance;
							}
						}

						cell = best;
						used.Add(cell);
					}

					result.Add((row[i], cell));
				}
			}

			return result;
		}

		static long Project(WVec vector, WVec axis)
		{
			return ((long)vector.X * axis.X + (long)vector.Y * axis.Y) / 1024;
		}
	}
}
