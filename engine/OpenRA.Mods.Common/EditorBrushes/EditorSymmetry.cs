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

using System.Collections.Generic;
using System.Linq;

namespace OpenRA.Mods.Common.Widgets
{
	/// <summary>
	/// Mirror toggles shared by the editor brushes and the paste brush. Mirror X flips the map left to right as it is seen
	/// on screen, and Mirror Y flips it top to bottom, both about the middle of the playable bounds. With both on the
	/// map is painted in all four quarters. On an isometric map a mirrored cell can fall half a cell to one side
	/// because of the staggered rows; cells that land outside the map are skipped.
	/// </summary>
	public static class EditorSymmetry
	{
		public static bool MirrorX;
		public static bool MirrorY;

		public static bool Active => MirrorX || MirrorY;

		/// <summary>The mirrored transforms that are on, not counting the identity.</summary>
		public static IEnumerable<(bool X, bool Y)> Variants()
		{
			if (MirrorX)
				yield return (true, false);

			if (MirrorY)
				yield return (false, true);

			if (MirrorX && MirrorY)
				yield return (true, true);
		}

		public static CPos Mirror(Map map, CPos cell, bool x, bool y)
		{
			if (map.Grid.Type == MapGridType.Rectangular)
			{
				var b = map.Bounds;
				return new CPos(x ? b.Left + b.Right - 1 - cell.X : cell.X, y ? b.Top + b.Bottom - 1 - cell.Y : cell.Y);
			}

			// Isometric: d = x - y runs across the screen and s = x + y runs down it (it is the row number).
			var d = cell.X - cell.Y;
			var s = cell.X + cell.Y;

			if (x)
				d = 2 * map.Bounds.Left + 2 * map.Bounds.Right - 2 - d;

			if (y)
				s = map.Bounds.Top + map.Bounds.Bottom - 1 - s;

			// Cells on odd rows sit half a cell across from those on even rows, so a mirror that swaps row parity needs a nudge.
			if (((d ^ s) & 1) != 0)
				d++;

			return new CPos((s + d) / 2, (s - d) / 2);
		}

		public static IEnumerable<CPos> Images(Map map, CPos cell)
		{
			return Variants().Select(v => Mirror(map, cell, v.X, v.Y));
		}

		/// <summary>The given cells plus their mirror images, without duplicates and inside the map.</summary>
		public static List<CPos> WithMirrors(Map map, IEnumerable<CPos> cells)
		{
			var result = new List<CPos>();
			var seen = new HashSet<CPos>();
			var original = cells as IList<CPos> ?? cells.ToList();
			foreach (var c in original)
				if (seen.Add(c))
					result.Add(c);

			if (!Active)
				return result;

			foreach (var c in original)
				foreach (var m in Images(map, c))
					if (map.Tiles.Contains(m) && seen.Add(m))
						result.Add(m);

			return result;
		}
	}
}
