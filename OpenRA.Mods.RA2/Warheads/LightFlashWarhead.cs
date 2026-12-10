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

using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Creates a short-lived light at the impact position, such as the glow of an explosion. " +
		"Requires the TemporaryLights trait on the world actor. Use it in a weapon as `Warhead@NAME: LightFlash`.")]
	public class LightFlashWarhead : Warhead
	{
		[Desc("Colour of the light, as hex RRGGBB. The default is a warm orange.")]
		public readonly Color Color = Color.FromArgb(255, 150, 60);

		[Desc("How far the light reaches. It fades out towards this distance. Cost grows with the square of this, so keep it small.")]
		public readonly WDist Range = WDist.FromCells(5);

		[Desc("How strongly the light tints what it lights, at its centre. 0 = no effect, 1 = adds the full colour.")]
		public readonly float Strength = 0.8f;

		[Desc("Extra plain brightening at the centre, on top of the coloured tint. Usually 0.")]
		public readonly float Intensity = 0f;

		[Desc("How long the light lasts, in ticks. 25 ticks is one second at the default game speed.")]
		public readonly int Duration = 12;

		[Desc("Number of brightness steps the light fades through. Fewer is cheaper. 1 = no fade.")]
		public readonly int FadeSteps = 3;

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			if (target.Type == TargetType.Invalid)
				return;

			var world = args.SourceActor.World;
			var pos = target.CenterPosition;

			// The light is purely cosmetic, so don't spend anything on impacts the local player can't see.
			if (world.FogObscures(pos))
				return;

			var lights = world.WorldActor.TraitOrDefault<TemporaryLights>();
			if (lights == null)
				return;

			var tint = Strength / 255f * new float3(Color.R, Color.G, Color.B);
			lights.Add(pos, Range, Intensity, tint, Duration, FadeSteps);
		}
	}
}
