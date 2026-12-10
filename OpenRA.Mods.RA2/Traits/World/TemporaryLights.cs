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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	[Desc("Manages short-lived lights, such as explosion flashes, on top of TerrainLighting, and limits how many can exist at once. " +
		"Add to the world actor, next to TerrainLighting.")]
	public class TemporaryLightsInfo : TraitInfo, IRulesetLoaded
	{
		[Desc("Maximum number of temporary lights alive at once. When the limit is reached, the light closest to expiring is dropped to make room for the new one. 0 turns temporary lights off.")]
		public readonly int MaxLights = 40;

		public void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			if (!rules.Actors[SystemActors.World].HasTraitInfo<TerrainLightingInfo>())
				throw new YamlException("TemporaryLights can only be used with the world TerrainLighting trait.");
		}

		public override object Create(ActorInitializer init) { return new TemporaryLights(init.World, this); }
	}

	public class TemporaryLights : ITick
	{
		sealed class Light
		{
			public int Token;
			public int Age;
			public int Duration;
			public int Steps;
			public int Level;
			public float Intensity;
			public float3 Tint;
		}

		readonly World world;
		readonly TemporaryLightsInfo info;
		readonly List<Light> lights = new();

		// Looked up on first use, because the world actor's traits are not all created yet when this one is.
		TerrainLighting terrainLighting;

		public TemporaryLights(World world, TemporaryLightsInfo info)
		{
			this.world = world;
			this.info = info;
		}

		TerrainLighting TerrainLighting => terrainLighting ??= world.WorldActor.TraitOrDefault<TerrainLighting>();

		/// <summary>
		/// Creates a light that fades out over duration ticks, in fadeSteps brightness steps.
		/// Each step costs one update of the lit terrain cells, so fewer steps is cheaper.
		/// </summary>
		public void Add(WPos pos, WDist range, float intensity, in float3 tint, int duration, int fadeSteps)
		{
			if (info.MaxLights <= 0 || duration <= 0)
				return;

			var terrain = TerrainLighting;
			if (terrain == null)
				return;

			// Make room by dropping whichever light would expire soonest.
			while (lights.Count >= info.MaxLights)
			{
				var soonest = 0;
				for (var i = 1; i < lights.Count; i++)
					if (lights[i].Duration - lights[i].Age < lights[soonest].Duration - lights[soonest].Age)
						soonest = i;

				terrain.RemoveLightSource(lights[soonest].Token);
				lights.RemoveAt(soonest);
			}

			var steps = Math.Max(1, fadeSteps);
			lights.Add(new Light
			{
				Token = terrain.AddLightSource(pos, range, intensity, tint),
				Duration = duration,
				Steps = steps,
				Level = steps,
				Intensity = intensity,
				Tint = tint
			});
		}

		void ITick.Tick(Actor self)
		{
			if (lights.Count == 0)
				return;

			var terrain = TerrainLighting;
			for (var i = lights.Count - 1; i >= 0; i--)
			{
				var light = lights[i];
				light.Age++;

				if (light.Age >= light.Duration)
				{
					terrain.RemoveLightSource(light.Token);
					lights.RemoveAt(i);
					continue;
				}

				// Brightness steps down in equal stages: Steps, Steps - 1, ... 1, then the light is removed.
				var remaining = light.Duration - light.Age;
				var level = (remaining * light.Steps + light.Duration - 1) / light.Duration;
				if (level == light.Level)
					continue;

				light.Level = level;
				var scale = (float)level / light.Steps;
				terrain.UpdateLightSource(light.Token, scale * light.Intensity, scale * light.Tint);
			}
		}
	}
}
