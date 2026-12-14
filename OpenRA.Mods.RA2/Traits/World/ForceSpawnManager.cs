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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	[Desc("Spawns hostile neutral forces at map spawn points (actors with ActorSpawner) at random intervals. Attach to the world actor.",
		"The owner must be a player defined by the map that is an enemy of the real players, such as the standard Creeps player.")]
	public class ForceSpawnManagerInfo : ConditionalTraitInfo, ILobbyOptions
	{
		[TranslationReference]
		[Desc("Descriptive label for the hostile mobs checkbox in the lobby.")]
		public readonly string CheckboxLabel = "checkbox-hostile-mobs.label";

		[TranslationReference]
		[Desc("Tooltip description for the hostile mobs checkbox in the lobby.")]
		public readonly string CheckboxDescription = "checkbox-hostile-mobs.description";

		[Desc("Default value of the hostile mobs checkbox in the lobby.")]
		public readonly bool CheckboxEnabled = true;

		[Desc("Prevent the hostile mobs state from being changed in the lobby.")]
		public readonly bool CheckboxLocked = false;

		[Desc("Whether to display the hostile mobs checkbox in the lobby.")]
		public readonly bool CheckboxVisible = true;

		[Desc("Display order for the hostile mobs checkbox in the lobby.")]
		public readonly int CheckboxDisplayOrder = 0;

		[Desc("Name of the map player that owns the spawned units.")]
		public readonly string Owner = "Creeps";

		[Desc("Ticks between spawns. Supports 1 or 2 values; with 2 the delay is picked at random between them.",
			"The default is one to five minutes at 25 ticks per second. The first spawn also waits one such delay.")]
		public readonly int[] SpawnInterval = { 1500, 7500 };

		[Desc("Which spawn points to use. A spawn point is used when one of its ActorSpawner Types is listed here, or when it lists none.")]
		public readonly HashSet<string> Types = new HashSet<string> { "Mobs" };

		[Desc("The table of forces to pick from. The key is only a name (use the @ suffix to keep keys unique), the value is the list of actors.",
			"For example:  waterthieves@patrol: waterthief, waterthief, waterthief")]
		public readonly Dictionary<string, string[]> Forces = new Dictionary<string, string[]>();

		[Desc("Optional chance weight per force, using the same keys as Forces. Forces that are not listed have a weight of 1.")]
		public readonly Dictionary<string, int> Weights = new Dictionary<string, int>();

		[Desc("No new force spawns while this many mobile units owned by the spawner's player are alive.")]
		public readonly int MaxMobUnits = 40;

		[Desc("Units are placed on free cells within this many cells of the spawn point.")]
		public readonly int SpawnRadius = 3;

		[Desc("A spawn point is not used when it is within this distance of an active player's start location.",
			"Beyond this, structures and units only block a spawn point while they can see it.")]
		public readonly WDist MinStartDistance = WDist.FromCells(30);

		[Desc("A spawn point is not used while any part of the area units would be placed on is visible to an active player.",
			"Visibility comes from any of the player's actors, structures and units alike.")]
		public readonly bool AvoidPlayerVision = true;

		[Desc("Ticks to wait before trying again when no spawn point was usable. The normal interval restarts after a spawn.")]
		public readonly int RetryDelay = 250;

		[Desc("Send each spawned force to attack-move to the start location of a random active player.",
			"If false the force stays put and only fights what comes near.")]
		public readonly bool HuntPlayers = true;

		[Desc("Every this many ticks, units of the spawner's player that have nothing to do are sent to attack-move again, " +
			"so mobs whose first order was lost, or that finished or lost their previous target, keep looking for bases. 0 disables it.",
			"Only used when HuntPlayers is true.")]
		public readonly int HuntRecheckInterval = 250;

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);

			if (SpawnInterval.Length == 0 || SpawnInterval.Length > 2)
				throw new YamlException($"{nameof(ForceSpawnManager)}.{nameof(SpawnInterval)} must be either 1 or 2 values");

			if (SpawnInterval.Length == 2 && SpawnInterval[0] >= SpawnInterval[1])
				throw new YamlException($"{nameof(ForceSpawnManager)}.{nameof(SpawnInterval)}'s first value must be less than the second value");

			if (SpawnInterval.Any(i => i < 0))
				throw new YamlException($"{nameof(ForceSpawnManager)}.{nameof(SpawnInterval)}'s value(s) must not be less than 0");

			foreach (var force in Forces)
			{
				if (force.Value.Length == 0)
					throw new YamlException($"{nameof(ForceSpawnManager)}.{nameof(Forces)} entry '{force.Key}' has no actors");

				foreach (var actor in force.Value)
				{
					if (!rules.Actors.TryGetValue(actor.ToLowerInvariant(), out var actorInfo))
						throw new YamlException($"{nameof(ForceSpawnManager)}.{nameof(Forces)} entry '{force.Key}' uses unknown actor '{actor}'");

					if (!actorInfo.HasTraitInfo<IPositionableInfo>())
						throw new YamlException($"{nameof(ForceSpawnManager)}.{nameof(Forces)} entry '{force.Key}': actor '{actor}' cannot be placed on the map");
				}
			}

			foreach (var weight in Weights)
			{
				if (!Forces.ContainsKey(weight.Key))
					throw new YamlException($"{nameof(ForceSpawnManager)}.{nameof(Weights)} entry '{weight.Key}' has no matching entry in {nameof(Forces)}");

				if (weight.Value < 0)
					throw new YamlException($"{nameof(ForceSpawnManager)}.{nameof(Weights)} entry '{weight.Key}' must not be negative");
			}
		}

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			yield return new LobbyBooleanOption(map, "hostile-mobs", CheckboxLabel, CheckboxDescription, CheckboxVisible, CheckboxDisplayOrder, CheckboxEnabled, CheckboxLocked);
		}

		public override object Create(ActorInitializer init) { return new ForceSpawnManager(this); }
	}

	public class ForceSpawnManager : ConditionalTrait<ForceSpawnManagerInfo>, ITick
	{
		bool enabled;
		bool initialized;
		Player owner;
		int countdown;
		int huntCountdown;

		public ForceSpawnManager(ForceSpawnManagerInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			base.Created(self);

			enabled = self.World.LobbyInfo.GlobalSettings.OptionOrDefault("hostile-mobs", Info.CheckboxEnabled);
		}

		void ITick.Tick(Actor self)
		{
			if (!enabled || IsTraitDisabled || Info.Forces.Count == 0)
				return;

			var world = self.World;

			if (!initialized)
			{
				initialized = true;

				// Maps without any spawn points cost nothing: the manager just switches itself off.
				if (!world.ActorsWithTrait<ActorSpawner>().Any(a => UsablePoint(a.Trait)))
				{
					enabled = false;
					return;
				}

				owner = world.Players.FirstOrDefault(p => p.InternalName == Info.Owner);
				if (owner == null)
				{
					Log.Write("debug", $"ForceSpawnManager: this map has no player named '{Info.Owner}', so no mobs will spawn.");
					enabled = false;
					return;
				}

				countdown = Util.RandomInRange(world.SharedRandom, Info.SpawnInterval);
			}

			if (Info.HuntPlayers && Info.HuntRecheckInterval > 0 && --huntCountdown <= 0)
			{
				huntCountdown = Info.HuntRecheckInterval;

				var idleMobs = world.Actors
					.Where(a => a.Owner == owner && a.IsInWorld && !a.IsDead && a.IsIdle
						&& (a.Info.HasTraitInfo<MobileInfo>() || a.Info.HasTraitInfo<AircraftInfo>()))
					.ToArray();

				if (idleMobs.Length > 0)
					Hunt(world, idleMobs);
			}

			if (--countdown > 0)
				return;

			if (CountMobs(world) >= Info.MaxMobUnits)
			{
				countdown = Util.RandomInRange(world.SharedRandom, Info.SpawnInterval);
				return;
			}

			var players = world.Players
				.Where(p => p != owner && p.Playable && !p.NonCombatant && p.WinState == WinState.Undefined)
				.ToArray();

			var points = world.ActorsWithTrait<ActorSpawner>()
				.Where(a => UsablePoint(a.Trait) && IsClear(world, a.Actor, players))
				.Select(a => a.Actor)
				.ToArray();

			// Nothing is clear right now, so look again shortly instead of waiting out a whole interval.
			if (points.Length == 0)
			{
				countdown = Info.RetryDelay;
				return;
			}

			countdown = Util.RandomInRange(world.SharedRandom, Info.SpawnInterval);

			var point = points.Random(world.SharedRandom);
			var force = ChooseForce(world.SharedRandom);

			SpawnForce(world, point, force.Key, force.Value);
		}

		bool IsClear(World world, Actor point, Player[] players)
		{
			var center = world.Map.CenterOfCell(point.Location);

			// Too close to where an active player started. Structures further out only matter through what they can see.
			foreach (var player in players)
				if (player.HomeLocation != CPos.Zero && (world.Map.CenterOfCell(player.HomeLocation) - center).Length < Info.MinStartDistance.Length)
					return false;

			if (!Info.AvoidPlayerVision)
				return true;

			// In sight of a player: any cell units could be placed on, plus a one cell margin.
			var cells = world.Map.FindTilesInCircle(point.Location, Info.SpawnRadius + 1).ToArray();
			foreach (var player in players)
			{
				if (player.Shroud.FogEnabled)
				{
					if (cells.Any(c => player.Shroud.IsVisible(c)))
						return false;
				}
				else if (SeenWithoutFog(world, center, player))
					return false;
			}

			return true;
		}

		// With fog of war off nothing is ever "visible but not explored", so fall back to each actor's own reveal range.
		// The margin covers the cells units get placed on around the point.
		bool SeenWithoutFog(World world, WPos center, Player player)
		{
			var margin = WDist.FromCells(Info.SpawnRadius + 1).Length;
			foreach (var revealer in world.ActorsWithTrait<RevealsShroud>())
			{
				if (revealer.Actor.Owner != player || revealer.Actor.IsDead || revealer.Trait.IsTraitDisabled)
					continue;

				if ((revealer.Actor.CenterPosition - center).HorizontalLength <= revealer.Trait.Range.Length + margin)
					return true;
			}

			return false;
		}

		bool UsablePoint(ActorSpawner point)
		{
			return !point.IsTraitDisabled && (point.Types.Count == 0 || Info.Types.Overlaps(point.Types));
		}

		int CountMobs(World world)
		{
			return world.Actors.Count(a => a.Owner == owner && a.IsInWorld && !a.IsDead
				&& (a.Info.HasTraitInfo<MobileInfo>() || a.Info.HasTraitInfo<AircraftInfo>()));
		}

		KeyValuePair<string, string[]> ChooseForce(Support.MersenneTwister random)
		{
			var total = 0;
			foreach (var force in Info.Forces)
				total += Weight(force.Key);

			if (total <= 0)
				return Info.Forces.First();

			var roll = random.Next(total);
			foreach (var force in Info.Forces)
			{
				roll -= Weight(force.Key);
				if (roll < 0)
					return force;
			}

			return Info.Forces.Last();
		}

		int Weight(string key)
		{
			return Info.Weights.TryGetValue(key, out var weight) ? weight : 1;
		}

		void SpawnForce(World world, Actor point, string forceName, string[] actorNames)
		{
			Log.Write("debug", $"ForceSpawnManager: spawning '{forceName}' at {point.Location}.");

			world.AddFrameEndTask(w =>
			{
				var spawned = new List<Actor>();
				foreach (var name in actorNames)
				{
					var info = w.Map.Rules.Actors[name.ToLowerInvariant()];
					var positionable = info.TraitInfo<IPositionableInfo>();

					if (!TryFindSpot(w, positionable, point.Location, out var cell, out var subCell))
						continue;

					spawned.Add(w.CreateActor(info.Name, new TypeDictionary
					{
						new OwnerInit(owner),
						new LocationInit(cell),
						new SubCellInit(subCell),
						new FacingInit(new WAngle(w.SharedRandom.Next(1024)))
					}));
				}

				if (!Info.HuntPlayers || spawned.Count == 0)
					return;

				Hunt(w, spawned);
			});
		}

		// Sends the actors to attack-move to a random active player's base. A structure the player owns right now is
		// preferred over the start location, because the start location is empty once the player has moved on.
		void Hunt(World world, IReadOnlyCollection<Actor> actors)
		{
			var targets = world.Players
				.Where(p => p != owner && p.Playable && !p.NonCombatant && p.WinState == WinState.Undefined)
				.ToArray();

			if (targets.Length == 0)
				return;

			var target = targets.Random(world.SharedRandom);

			CPos? destination = null;
			var buildings = world.ActorsHavingTrait<Building>()
				.Where(a => a.Owner == target && a.IsInWorld && !a.IsDead && !a.Info.HasTraitInfo<LineBuildNodeInfo>())
				.ToArray();

			if (buildings.Length > 0)
				destination = buildings.Random(world.SharedRandom).Location;
			else if (target.HomeLocation != CPos.Zero)
				destination = target.HomeLocation;

			if (destination == null)
			{
				Log.Write("debug", $"ForceSpawnManager: no destination found for player '{target.InternalName}', mobs stay where they are.");
				return;
			}

			Log.Write("debug", $"ForceSpawnManager: sending {actors.Count} unit(s) to attack-move to {destination.Value} (player '{target.InternalName}').");

			foreach (var actor in actors)
				if (!actor.IsDead && actor.IsInWorld)
					actor.ResolveOrder(new Order("AttackMove", actor, Target.FromCell(world, destination.Value), false));
		}

		bool TryFindSpot(World world, IPositionableInfo positionable, CPos center, out CPos cell, out SubCell subCell)
		{
			foreach (var candidate in world.Map.FindTilesInCircle(center, Info.SpawnRadius).OrderBy(c => (c - center).LengthSquared))
			{
				var sub = positionable.SharesCell ? world.ActorMap.FreeSubCell(candidate) : SubCell.FullCell;
				if (sub == SubCell.Invalid)
					continue;

				if (!positionable.CanEnterCell(world, null, candidate, sub))
					continue;

				cell = candidate;
				subCell = sub;
				return true;
			}

			cell = center;
			subCell = SubCell.Invalid;
			return false;
		}
	}
}
