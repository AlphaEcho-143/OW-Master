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
using OpenRA;
using OpenRA.GameRules;
using OpenRA.Primitives; // Fixes: 'TypeDictionary' namespace error
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Warheads
{
    [Desc("Spawns a temporary, non-interactive light source actor upon impact.")]
    public class LightFlashWarhead : Warhead
    {
        [Desc("The actor type template name to spawn at the impact point.")]
        [ActorReference] public readonly string Actor = "FlashTest";

        public override void DoImpact(in Target target, WarheadArgs args)
        {
            if (target.Type == TargetType.Invalid)
                return;

            var firedBy = args.SourceActor;
            var world = firedBy.World;
            var pos = target.CenterPosition;

            // Fixes: Streamlined to match OpenRA's native CreateActor signature exactly.
            // Under the hood, the engine looks up the actor rules via string name automagically.
            world.AddFrameEndTask(w => w.CreateActor(Actor, new TypeDictionary
            {
                new CenterPositionInit(pos),
                new OwnerInit(firedBy.Owner)
            }));
        }
    }
}