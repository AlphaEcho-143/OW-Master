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

using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Spawns an actor at the impact cell, owned by the player who fired the weapon. " +
		"Give the actor KillsSelf to make it short lived. Use it in a weapon as `Warhead@NAME: SpawnTemporaryActor`.")]
	public class SpawnTemporaryActorWarhead : Warhead, IRulesetLoaded<WeaponInfo>
	{
		[FieldLoader.Require]
		[ActorReference]
		[Desc("Actor names. When more than one is given, one is picked at random for each impact.")]
		public readonly string[] Actors = null;

		[Desc("Chance (percent) that an actor is spawned at each impact.")]
		public readonly int Chance = 100;

		[Desc("Do not spawn if the impact cell can't be built on by the actor, e.g. water or off-map cells.")]
		public readonly bool RequireGroundCell = true;

		public void RulesetLoaded(Ruleset rules, WeaponInfo info)
		{
			foreach (var name in Actors)
				if (!rules.Actors.ContainsKey(name.ToLowerInvariant()))
					throw new YamlException($"SpawnTemporaryActor: actor '{name}' is not defined in the rules.");
		}

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;
			if (firedBy == null || target.Type == TargetType.Invalid || Actors.Length == 0)
				return;

			var world = firedBy.World;
			var cell = world.Map.CellContaining(target.CenterPosition);
			if (!world.Map.Contains(cell))
				return;

			if (RequireGroundCell && !IsValidTarget(world.Map.GetTerrainInfo(cell).TargetTypes))
				return;

			if (Chance < 100 && world.SharedRandom.Next(100) >= Chance)
				return;

			var name = Actors.Length == 1 ? Actors[0] : Actors.Random(world.SharedRandom);
			var owner = firedBy.Owner;

			world.AddFrameEndTask(w => w.CreateActor(name, new TypeDictionary
			{
				new OwnerInit(owner),
				new LocationInit(cell)
			}));
		}
	}
}
