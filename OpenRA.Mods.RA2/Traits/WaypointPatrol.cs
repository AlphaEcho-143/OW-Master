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
using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Turns a waypoint chain into a looping patrol. When a queued (shift) move or attack-move is placed on a waypoint that is already in the queue, the actor patrols the path, attack-moving to each point and pausing at each one.")]
	public class WaypointPatrolInfo : ConditionalTraitInfo, Requires<IMoveInfo>
	{
		[Desc("How long to wait at each waypoint, in ticks. 250 is ten seconds at 25 ticks per second.")]
		public readonly int PauseTicks = 250;

		[Desc("How close in cells (in either direction) the last waypoint has to be to an earlier one to close the loop.")]
		public readonly int MatchRadius = 1;

		[Desc("How close in cells the actor has to get to a waypoint before it counts as reached.")]
		public readonly int ArrivalRange = 2;

		[Desc("Color of the target line while patrolling.")]
		public readonly Color TargetLineColor = Color.Yellow;

		public override object Create(ActorInitializer init) { return new WaypointPatrol(this); }
	}

	public class WaypointPatrol : ConditionalTrait<WaypointPatrolInfo>, IResolveOrder, ITick
	{
		IMove move;
		bool pending;

		public WaypointPatrol(WaypointPatrolInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			base.Created(self);

			move = self.Trait<IMove>();
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (IsTraitDisabled || !order.Queued)
				return;

			// Just note that a waypoint was queued. The movement traits queue the actual activity during order
			// resolution, and the check below runs afterwards, once the queue is complete.
			if (order.OrderString == "Move" || order.OrderString == "AttackMove" || order.OrderString == "AssaultMove")
				pending = true;
		}

		void ITick.Tick(Actor self)
		{
			if (!pending)
				return;

			pending = false;

			if (IsTraitDisabled)
				return;

			var cells = new List<CPos>();
			Activity patrol = null;

			for (var a = self.CurrentActivity; a != null; a = a.NextActivity)
			{
				if (a.IsCanceling)
					continue;

				if (a is PatrolActivity)
					patrol = a;

				foreach (var node in a.TargetLineNodes(self))
					if (node.Target.Type == TargetType.Terrain)
						cells.Add(self.World.Map.CellContaining(node.Target.CenterPosition));
			}

			// A patrol never finishes, so anything queued behind it would never run. End the patrol and let the queue go on.
			if (patrol != null)
			{
				if (patrol.NextActivity != null)
					patrol.Cancel(self, true);

				return;
			}

			// The last waypoint has to land on an earlier one. The one just before it is left out, so that
			// two waypoints next to each other don't count as a loop.
			if (cells.Count < 3)
				return;

			var last = cells[cells.Count - 1];
			var loopStart = -1;
			for (var i = 0; i < cells.Count - 2; i++)
			{
				var difference = cells[i] - last;
				if (Math.Max(Math.Abs(difference.X), Math.Abs(difference.Y)) <= Info.MatchRadius)
				{
					loopStart = i;
					break;
				}
			}

			if (loopStart < 0)
				return;

			// Drop the closing waypoint: it is the loop start again.
			cells.RemoveAt(cells.Count - 1);

			self.QueueActivity(false, new PatrolActivity(move, cells.ToArray(), loopStart, Info.PauseTicks, Info.ArrivalRange, Info.TargetLineColor));
			self.ShowTargetLines();
		}
	}
}
