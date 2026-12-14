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
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public interface IShotClearanceInfo
	{
		bool HasClearShot(World world, WPos source, WPos target);
	}

	public static class ShotClearance
	{
		const int CacheLimit = 200000;

		// The result is a pure function of the map, the (snapped) positions and the projectile settings,
		// so the cache never changes what the simulation decides, only how fast it decides it.
		static Map cachedMap;
		static readonly Dictionary<(int, int, int, int, int, int, BulletInfo), bool> Cache = new();

		public static bool IsClear(World world, WPos source, WPos target, BulletInfo info)
		{
			if (!info.RequiresClearShot)
				return true;

			var map = world.Map;
			if (cachedMap != map || Cache.Count > CacheLimit)
			{
				Cache.Clear();
				cachedMap = map;
			}

			var key = (source.X >> 9, source.Y >> 9, source.Z >> 8, target.X >> 9, target.Y >> 9, target.Z >> 8, info);
			if (Cache.TryGetValue(key, out var result))
				return result;

			// Evaluate from the centres of the cache buckets so that every query in a bucket gets the same answer
			var from = new WPos((key.Item1 << 9) + 256, (key.Item2 << 9) + 256, (key.Item3 << 8) + 128);
			var to = new WPos((key.Item4 << 9) + 256, (key.Item5 << 9) + 256, (key.Item6 << 8) + 128);
			result = Evaluate(map, from, to, info);
			Cache[key] = result;
			return result;
		}

		static bool Evaluate(Map map, WPos from, WPos to, BulletInfo info)
		{
			var angle = info.LaunchAngle.Length > 1
				? new WAngle((info.LaunchAngle[0].Angle + info.LaunchAngle[1].Angle) / 2)
				: info.LaunchAngle[0];

			var distance = (to - from).HorizontalLength;
			var steps = (distance / 512).Clamp(2, 64);
			for (var i = 1; i < steps; i++)
			{
				var p = WPos.LerpQuadratic(from, to, angle, i, steps);

				// Ignore the start (the shooter's own cell) and the end (an explosion this close still hits the target)
				if ((p - from).HorizontalLength < 512 || (to - p).HorizontalLength < 1024)
					continue;

				if (!map.Contains(map.CellContaining(p)))
					continue;

				if (map.DistanceAboveTerrain(p).Length < 0)
					return false;
			}

			return true;
		}
	}

	public static class ShotPositions
	{
		public const int SearchRadius = 8;
		public const int MaxRepositions = 3;
		public const int GiveUpTicks = 125;

		// Finds the nearest cell the actor can move to from which at least one armament has a clear shot at the target.
		public static CPos? FindFiringCell(Actor self, Mobile mobile, AttackBase attack, in Target target)
		{
			var armaments = attack.ChooseArmamentsForTarget(target, true).Where(a => !a.IsTraitPaused).ToList();
			if (armaments.Count == 0)
				return null;

			var world = self.World;
			var map = world.Map;
			var pathFinder = world.WorldActor.Trait<IPathFinder>();
			var origin = self.Location;
			var t = target;

			foreach (var cell in map.FindTilesInCircle(origin, SearchRadius).OrderBy(c => (c - origin).LengthSquared))
			{
				if (cell == origin || !mobile.CanEnterCell(cell))
					continue;

				var pos = map.CenterOfCell(cell);
				var usable = false;
				foreach (var a in armaments)
				{
					if (!t.IsInRange(pos, a.MaxRange()))
						continue;

					if (a.Weapon.MinRange != WDist.Zero && t.IsInRange(pos, a.Weapon.MinRange))
						continue;

					if (a.HasClearShotFrom(self, pos, t))
					{
						usable = true;
						break;
					}
				}

				if (usable && pathFinder.PathExistsForLocomotor(mobile.Locomotor, origin, cell))
					return cell;
			}

			return null;
		}
	}
}
