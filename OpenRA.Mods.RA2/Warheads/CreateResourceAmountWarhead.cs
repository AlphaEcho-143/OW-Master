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
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Creates a fixed total amount of resources, spread evenly over the cells of a circle or ring. " +
		"Use it in a weapon as `Warhead@NAME: CreateResourceAmount`.")]
	public class CreateResourceAmountWarhead : Warhead
	{
		[Desc("Size of the area. The resources are spread within this area.", "Provide 2 values for a ring effect (outer/inner).")]
		public readonly int[] Size = { 0, 0 };

		[FieldLoader.Require]
		[Desc("Which resource type to add.")]
		public readonly string AddsResourceType = null;

		[Desc("Total number of resource units (density points) to spread over the area. " +
			"Each unit is worth the resource's value in PlayerResources.ResourceValues.")]
		public readonly int Amount = 5;

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			if (target.Type == TargetType.Invalid || Amount <= 0)
				return;

			var firedBy = args.SourceActor;
			var pos = target.CenterPosition;
			var world = firedBy.World;
			var dat = world.Map.DistanceAboveTerrain(pos);
			if (dat > AirThreshold)
				return;

			var targetTile = world.Map.CellContaining(pos);

			var minRange = (Size.Length > 1 && Size[1] > 0) ? Size[1] : 0;
			var maxRange = Size.Length > 0 ? Size[0] : 0;

			// Nearest cells first, so a small Amount lands near the impact point.
			var cells = world.Map.FindTilesInAnnulus(targetTile, minRange, maxRange)
				.OrderBy(c => (c - targetTile).LengthSquared)
				.ToList();

			var resourceLayer = world.WorldActor.Trait<IResourceLayer>();
			var remaining = Amount;

			// Hand out one unit per cell per pass, so the total is spread evenly.
			// Stops when everything is placed or no cell can take any more.
			while (remaining > 0)
			{
				var placedThisPass = 0;
				foreach (var cell in cells)
				{
					if (remaining == 0)
						break;

					if (!resourceLayer.CanAddResource(AddsResourceType, cell))
						continue;

					resourceLayer.AddResource(AddsResourceType, cell);
					remaining--;
					placedThisPass++;
				}

				if (placedThisPass == 0)
					break;
			}
		}
	}
}
