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

namespace OpenRA.Mods.Common.Traits
{
	/// <summary>
	/// Helpers for aircraft that should arrive from the map edge closest to the owner's spawn point.
	/// All methods report failure when the owner has no spawn point (no spawn points defined on the map,
	/// map players, spectators), so callers can keep their normal behaviour.
	/// </summary>
	public static class OwnerEdgeApproach
	{
		static readonly WDist Margin = new(5120);

		static bool TryGetEdge(Player owner, out WPos edge)
		{
			edge = WPos.Zero;

			// SpawnPoint is only set when the map defines spawn points and the player was assigned one.
			if (owner == null || owner.SpawnPoint <= 0)
				return false;

			var map = owner.World.Map;
			var home = owner.HomeLocation;
			if (!map.Contains(home))
				return false;

			edge = map.CenterOfCell(map.ChooseClosestEdgeCell(home));
			return true;
		}

		/// <summary>
		/// Facing for an aircraft that flies from the owner's closest map edge to the target, snapped to the
		/// given number of facings. Returns null if there is no usable approach.
		/// </summary>
		public static WAngle? GetFacing(Player owner, WPos target, int quantizedFacings)
		{
			if (!TryGetEdge(owner, out var edge))
				return null;

			var delta = new WVec(target.X - edge.X, target.Y - edge.Y, 0);

			// Target is on top of the edge point: there is no meaningful approach direction.
			if (delta.HorizontalLengthSquared < 1024L * 1024L)
				return null;

			var facing = delta.Yaw;
			if (quantizedFacings > 0)
			{
				var step = (facing.Angle * quantizedFacings + 512) / 1024 % quantizedFacings;
				facing = new WAngle(1024 * step / quantizedFacings);
			}

			return facing;
		}

		/// <summary>
		/// Straight flight line through the target that starts outside the map on the owner's side and ends
		/// outside the map on the far side. The start is at least a map width away from the target, which keeps
		/// delivery times close to the fixed-distance default. Returns false if there is no usable approach.
		/// </summary>
		public static bool TryGetApproach(Player owner, WPos target, out WPos start, out WPos end, out WAngle facing)
		{
			start = end = target;
			facing = WAngle.Zero;

			if (!TryGetEdge(owner, out var edge))
				return false;

			var delta = new WVec(target.X - edge.X, target.Y - edge.Y, 0);
			var length = delta.HorizontalLength;
			if (length < 1024)
				return false;

			var map = owner.World.Map;
			var direction = delta * 1024 / length;

			var minimum = map.Bounds.Width * 1024;
			var behind = map.DistanceToEdge(target, -direction).Length + Margin.Length;
			var ahead = map.DistanceToEdge(target, direction).Length + Margin.Length;

			start = target - Math.Max(minimum, behind) * direction / 1024;
			end = target + ahead * direction / 1024;
			facing = delta.Yaw;
			return true;
		}
	}
}
