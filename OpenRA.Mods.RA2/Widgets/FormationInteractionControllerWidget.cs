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
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Widgets
{
	[Desc("Replaces WorldInteractionController. Holding the move button and dragging sets the facing the units end up with, and spreads a group into ranks. A plain click behaves as normal.")]
	public class FormationInteractionControllerWidget : WorldInteractionControllerWidget
	{
		[Desc("How far in pixels the mouse has to move with the button held before it counts as a drag.")]
		public readonly int DragDeadzone = 24;

		[Desc("Distance between neighbouring units in a formation, in cells.")]
		public readonly int Spacing = 1;

		[Desc("Most units placed in a single rank.")]
		public readonly int MaxRankWidth = 10;

		readonly WorldRenderer worldRenderer;

		// Drag state. tracking: the button went down on something that is a plain move. dragging: it has since left the deadzone.
		bool tracking;
		bool dragging;
		int2 anchorView;
		int2 currentView;
		WPos anchorPosition;
		CPos anchorCell;
		List<Actor> candidates = new List<Actor>();

		[ObjectCreator.UseCtor]
		public FormationInteractionControllerWidget(World world, WorldRenderer worldRenderer)
			: base(world, worldRenderer)
		{
			this.worldRenderer = worldRenderer;
		}

		// The drag only works when the move button is the right button and does not double as the map scroll button.
		// With the classic mouse style or the alternate scroll button option the viewport takes right drags, so we step aside.
		bool FeatureActive()
		{
			var gameSettings = Game.Settings.Game;
			return World.OrderGenerator is UnitOrderGenerator && !gameSettings.UseClassicMouseStyle && !gameSettings.UseAlternateScrollButton;
		}

		void ResetDrag(MouseInput mi)
		{
			if (tracking)
				YieldMouseFocus(mi);

			tracking = false;
			dragging = false;
			candidates.Clear();
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (!FeatureActive())
			{
				ResetDrag(mi);
				return base.HandleMouseInput(mi);
			}

			var viewport = worldRenderer.Viewport;

			if (mi.Event == MouseInputEvent.Down && mi.Button == MouseButton.Right)
			{
				ResetDrag(mi);

				// Only start tracking when the click would be a plain move. Attacks, captures, enters and so on stay untouched.
				var cell = viewport.ViewToWorld(mi.Location);
				var worldPixel = viewport.ViewToWorldPx(mi.Location);
				var orders = World.OrderGenerator.Order(World, cell, worldPixel, mi)
					.Where(o => o != null && o.OrderString != "CreateGroup")
					.ToList();

				if (orders.Count > 0 && orders.All(o => o.OrderString == "Move") && TakeMouseFocus(mi))
				{
					tracking = true;
					anchorView = currentView = mi.Location;
					anchorPosition = worldRenderer.ProjectedPosition(worldPixel);
					// The cell has to come from ViewToWorld, which accounts for terrain height. ProjectedPosition assumes
					// ground level, so on raised terrain it lands several cells too far north. It is still fine for the
					// drag direction, since both ends of the drag are off by the same amount.
					anchorCell = World.Map.Clamp(cell);
					candidates = orders.Select(o => o.Subject).Distinct().ToList();
				}
			}
			else if (tracking && mi.Event == MouseInputEvent.Move)
			{
				currentView = mi.Location;
				if (!dragging && (currentView - anchorView).Length > DragDeadzone)
					dragging = true;
			}
			else if (tracking && mi.Event == MouseInputEvent.Up && mi.Button == MouseButton.Right)
			{
				var wasDragging = dragging;
				var queued = mi.Modifiers.HasModifier(Modifiers.Shift);
				var facing = FacingFromDrag(mi.Location);

				// Work out the slots before resetting, because the reset clears the list of selected units.
				var slots = wasDragging ? Layout(facing) : null;

				ResetDrag(mi);

				// A plain click falls through to the normal move order below.
				if (wasDragging)
				{
					IssueFormation(slots, facing, queued);
					return true;
				}
			}

			return base.HandleMouseInput(mi);
		}

		WAngle FacingFromDrag(int2 view)
		{
			var position = worldRenderer.ProjectedPosition(worldRenderer.Viewport.ViewToWorldPx(view));
			return (position - anchorPosition).Yaw;
		}

		List<Actor> LiveCandidates()
		{
			return candidates.Where(a => !a.IsDead && a.IsInWorld && a.Owner == World.LocalPlayer).ToList();
		}

		List<(Actor Actor, CPos Cell)> Layout(WAngle facing)
		{
			return FormationLayout.Assign(World, LiveCandidates(), World.Map.CenterOfCell(anchorCell), facing, Spacing, MaxRankWidth);
		}

		void IssueFormation(List<(Actor Actor, CPos Cell)> slots, WAngle facing, bool queued)
		{
			var orders = new List<Order>();
			foreach (var (actor, cell) in slots)
			{
				var withFacing = actor.TraitOrDefault<MoveWithFacing>();
				if (withFacing != null && !withFacing.IsTraitDisabled)
					orders.Add(new Order(MoveWithFacingInfo.OrderID, actor, Target.FromCell(World, cell), queued) { ExtraData = (uint)facing.Angle });
				else
					orders.Add(new Order("Move", actor, Target.FromCell(World, cell), queued));
			}

			if (orders.Count == 0)
				return;

			var array = orders.ToArray();
			array.PlayVoiceForOrders();

			var flashed = false;
			foreach (var order in array)
			{
				if (!flashed)
				{
					foreach (var notify in World.WorldActor.TraitsImplementing<INotifyOrderIssued>())
						flashed = notify.OrderIssued(World, order.Target);
				}

				World.IssueOrder(order);
			}
		}

		public override void Draw()
		{
			base.Draw();

			if (!tracking || !dragging)
				return;

			var renderer = Game.Renderer.RgbaColorRenderer;
			var facing = FacingFromDrag(currentView);
			var viewport = worldRenderer.Viewport;
			var forward = new WVec(0, -512, 0).Rotate(WRot.FromYaw(facing));

			// The drag line, with an arrow head at the mouse.
			var dx = (float)(currentView.X - anchorView.X);
			var dy = (float)(currentView.Y - anchorView.Y);
			var length = (float)Math.Sqrt(dx * dx + dy * dy);
			if (length > 0)
			{
				var ux = dx / length;
				var uy = dy / length;
				var tip = new float3(currentView.X, currentView.Y, 0);
				renderer.DrawLine(new float3(anchorView.X, anchorView.Y, 0), tip, 2, Color.White);
				renderer.DrawLine(tip, new float3(tip.X - 10 * ux + 5 * uy, tip.Y - 10 * uy - 5 * ux, 0), 2, Color.White);
				renderer.DrawLine(tip, new float3(tip.X - 10 * ux - 5 * uy, tip.Y - 10 * uy + 5 * ux, 0), 2, Color.White);
			}

			// One box per unit where it will stand, with a short tick showing the way it will face.
			foreach (var (_, cell) in Layout(facing))
			{
				var center = World.Map.CenterOfCell(cell);
				var from = viewport.WorldToViewPx(worldRenderer.ScreenPxPosition(center));
				var to = viewport.WorldToViewPx(worldRenderer.ScreenPxPosition(center + forward));

				renderer.DrawRect(new float3(from.X - 4, from.Y - 4, 0), new float3(from.X + 4, from.Y + 4, 0), 1, Color.LimeGreen);
				renderer.DrawLine(new float3(from.X, from.Y, 0), new float3(to.X, to.Y, 0), 2, Color.LimeGreen);
			}
		}
	}
}
