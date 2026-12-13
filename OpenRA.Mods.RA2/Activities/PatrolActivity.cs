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
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	/// <summary>
	/// Walks a list of waypoints as attack-moves, waits at each one, and when it reaches the end goes back to
	/// the loop start. It never finishes on its own: any new unqueued order cancels it like any other activity.
	/// </summary>
	public class PatrolActivity : Activity
	{
		readonly IMove move;
		readonly CPos[] points;
		readonly int loopStart;
		readonly int pauseTicks;
		readonly int arrivalRange;
		readonly Color lineColor;

		// The waypoint being approached, or the one that comes next while pausing.
		int legIndex;
		bool moveNext = true;

		public PatrolActivity(IMove move, CPos[] points, int loopStart, int pauseTicks, int arrivalRange, Color lineColor)
		{
			this.move = move;
			this.points = points;
			this.loopStart = loopStart;
			this.pauseTicks = pauseTicks;
			this.arrivalRange = arrivalRange;
			this.lineColor = lineColor;
		}

		int Next(int index)
		{
			return index + 1 < points.Length ? index + 1 : loopStart;
		}

		public override bool Tick(Actor self)
		{
			// Only reached when there is no child, so the previous leg or pause has finished.
			if (IsCanceling)
				return true;

			if (moveNext)
			{
				var cell = points[legIndex];

				// An attack-move, so the unit engages whatever it meets on the way.
				QueueChild(new AttackMoveActivity(self, () => move.MoveTo(cell, arrivalRange, null, true, lineColor)));
				moveNext = false;
			}
			else
			{
				// The pause is an attack-move too, so the unit still reacts to enemies while it waits.
				QueueChild(new AttackMoveActivity(self, () => new Wait(pauseTicks)));
				legIndex = Next(legIndex);
				moveNext = true;
			}

			return false;
		}

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			// The path from here: the rest of the lead-in, then around the loop.
			for (var i = legIndex; i < points.Length; i++)
				yield return new TargetLineNode(Target.FromCell(self.World, points[i]), lineColor);

			for (var i = loopStart; i < legIndex; i++)
				yield return new TargetLineNode(Target.FromCell(self.World, points[i]), lineColor);
		}
	}
}
