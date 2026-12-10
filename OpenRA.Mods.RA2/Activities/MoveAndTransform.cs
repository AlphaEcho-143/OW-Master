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
using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	/// <summary>
	/// Moves to the given cell (its center) and then transforms. Like any activity it is cancelled by a new order.
	/// </summary>
	public class MoveAndTransform : Activity
	{
		readonly TransformsWithPlacement transforms;
		readonly CPos cell;
		readonly IMove move;

		int waited;
		bool transformQueued;

		public MoveAndTransform(Actor self, TransformsWithPlacement transforms, CPos cell)
		{
			this.transforms = transforms;
			this.cell = cell;
			move = self.Trait<IMove>();
		}

		protected override void OnFirstRun(Actor self)
		{
			if (self.Location != cell)
				QueueChild(move.MoveTo(cell, 0, targetLineColor: Color.Green));
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling)
				return true;

			// This only runs once the move (if any) has finished.
			if (!transformQueued)
			{
				// The spot may have been taken or unreachable by the time we arrive.
				if (self.Location != cell)
				{
					transforms.NotifyCannotDeploy();
					return true;
				}

				if (!transforms.CanDeploy())
				{
					// Friendly units we told to move aside may still be on their way out.
					if (waited++ < transforms.ClearanceWaitTicks && transforms.CanDeployAt(transforms.TopLeftFor(cell), true))
						return false;

					transforms.NotifyCannotDeploy();
					return true;
				}

				transformQueued = true;
				QueueChild(transforms.GetTransformActivity());
				return false;
			}

			return true;
		}

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (!transformQueued)
				yield return new TargetLineNode(Target.FromCell(self.World, cell), Color.Green);
		}
	}
}
