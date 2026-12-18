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

namespace OpenRA.Mods.Common.Widgets
{
	public enum BrushShape { Square, Circle, Diamond }

	public enum BrushMode { Terrain, Raise, Lower, Level, Plateau, Smooth, Ramp }

	/// <summary>Brush settings shared by the tile and height brushes and the editor's brush options panel.</summary>
	public static class EditorBrushOptions
	{
		public const int MaxSize = 15;
		public const int MaxLevel = 16;

		public static int Size { get; private set; } = 1;
		public static BrushShape Shape = BrushShape.Square;

		/// <summary>When on, the tile brush swaps in edge tiles where terrains meet (needs EditorAutoTileRule entries).</summary>
		public static bool AutoEdges = true;

		/// <summary>When on, height changes get cliff wall tiles placed around them (needs an EditorElevationRule).</summary>
		public static bool AutoCliffs = true;

		/// <summary>The cliff style the elevation tools place and the cliff replace brush paints: 0 is the standard rim, 1 the alternate rim.</summary>
		public static int CliffStyle;

		public static bool AltCliffs => CliffStyle == 1;

		/// <summary>When on, the road brush paints the middle of a wide (three tile) road instead of the narrow road.</summary>
		public static bool WideRoads;

		/// <summary>The height, in steps, that the Plateau brush sets cells to.</summary>
		public static int Level { get; private set; } = 1;

		public static void ChangeLevel(int delta)
		{
			Level = (Level + delta).Clamp(0, MaxLevel);
		}

		public static void ChangeSize(int delta)
		{
			Size = (Size + delta).Clamp(1, MaxSize);
		}

		/// <summary>The cells covered by the brush when centred on the given cell.</summary>
		public static IEnumerable<CPos> CellsAround(CPos center)
		{
			var low = -(Size - 1) / 2;
			var high = Size / 2;
			var mid = (low + high) / 2.0;
			var radius = Size / 2.0;

			for (var y = low; y <= high; y++)
			{
				for (var x = low; x <= high; x++)
				{
					var dx = x - mid;
					var dy = y - mid;
					var inside = Shape switch
					{
						BrushShape.Circle => dx * dx + dy * dy <= radius * radius,
						BrushShape.Diamond => Math.Abs(dx) + Math.Abs(dy) <= radius,
						_ => true,
					};

					if (inside)
						yield return center + new CVec(x, y);
				}
			}
		}

		/// <summary>Every cell crossed by a straight line from a to b, inclusive.</summary>
		public static IEnumerable<CPos> CellsOnLine(CPos a, CPos b)
		{
			var dx = Math.Abs(b.X - a.X);
			var dy = Math.Abs(b.Y - a.Y);
			var sx = a.X < b.X ? 1 : -1;
			var sy = a.Y < b.Y ? 1 : -1;
			var err = dx - dy;
			var x = a.X;
			var y = a.Y;

			while (true)
			{
				yield return new CPos(x, y);
				if (x == b.X && y == b.Y)
					yield break;

				var e2 = 2 * err;
				if (e2 > -dy)
				{
					err -= dy;
					x += sx;
				}

				if (e2 < dx)
				{
					err += dx;
					y += sy;
				}
			}
		}
	}
}
