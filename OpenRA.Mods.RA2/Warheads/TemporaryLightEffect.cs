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
using System.Drawing;
using OpenRA;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits; // Ensure this is present to see TerrainLighting traits

namespace OpenRA.Mods.Common.Warheads
{
    public class TemporaryLightEffect : IEffect
    {
        readonly WPos position;
        readonly int maxTicks;
        readonly WDist radius;
        readonly Color color;
        
        readonly TerrainLighting terrainLighting;
        int lightingToken = -1;
        int ticks;

        public TemporaryLightEffect(WPos position, int duration, WDist radius, Color color, World world)
        {
            this.position = position;
            this.maxTicks = duration;
            this.radius = radius;
            this.color = color;

            // 1. Grab the global world lighting engine
            terrainLighting = world.WorldActor.TraitOrDefault<TerrainLighting>();

            // 2. Immediately register our temporary light source and store the integer token.
            // Convert our standard Color object into the 'float3' tint the engine expects.
            if (terrainLighting != null)
            {
                var tint = new float3(color.R / 255f, color.G / 255f, color.B / 255f);
                
                // For 'Intensity', 1.0f is a solid starting baseline, or you can pass it in as a parameter.
                lightingToken = terrainLighting.AddLightSource(position, radius, 1.0f, tint);
            }
        }

        public void Tick(World world)
        {
            if (ticks >= maxTicks)
            {
                // 3. Time's up! Unregister our light source using the token before disappearing
                if (terrainLighting != null && lightingToken != -1)
                {
                    terrainLighting.RemoveLightSource(lightingToken);
                }

                world.AddFrameEndTask(w => w.Remove(this));
                return;
            }

            // Optional: If you want the light to fade over time instead of popping out instantly:
            // if (terrainLighting != null && lightingToken != -1)
            // {
            //     float fade = 1.0f - ((float)ticks / maxTicks);
            //     var tint = new float3((color.R / 255f) * fade, (color.G / 255f) * fade, (color.B / 255f) * fade);
            //     terrainLighting.UpdateLightSource(lightingToken, position, radius, fade, tint);
            // }

            ticks++;
        }

        public IEnumerable<IRenderable> Render(WorldRenderer wr)
        {
            // The TerrainLighting system automatically intercepts our token and draws it.
            // We return nothing to the standard sprite renderer loop.
            yield break;
        }
    }
}