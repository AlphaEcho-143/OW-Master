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
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Orders;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Orders
{
	/// <summary>
	/// Lets the player pick where a deploying actor's building goes, using the same footprint preview as normal building placement.
	/// Left click orders the nearest eligible actor to move there and deploy, right click cancels.
	/// </summary>
	public class TransformPlacementOrderGenerator : IOrderGenerator
	{
		readonly string worldDefaultCursor = ChromeMetrics.Get<string>("WorldDefaultCursor");
		readonly World world;
		readonly List<TransformsWithPlacement> deployers = new List<TransformsWithPlacement>();
		readonly ActorInfo actorInfo;
		readonly BuildingInfo buildingInfo;
		readonly bool queued;

		Viewport viewport;
		IPlaceBuildingPreview preview;
		CPos lastCell;

		public TransformPlacementOrderGenerator(TransformsWithPlacement first, bool queued)
		{
			world = first.Self.World;
			actorInfo = first.IntoActorInfo;
			buildingInfo = first.IntoBuildingInfo;
			this.queued = queued;
			deployers.Add(first);
		}

		public void AddDeployer(TransformsWithPlacement deployer)
		{
			// Only actors that deploy into the same building can share one placement.
			if (deployer.IntoActorInfo == actorInfo && !deployers.Contains(deployer))
				deployers.Add(deployer);
		}

		CPos TopLeft
		{
			get
			{
				// The viewport only exists once we have rendered, which always happens before the first click.
				if (viewport == null)
					return lastCell;

				var offsetPos = Viewport.LastMousePos;
				if (preview != null)
					offsetPos += preview.TopLeftScreenOffset;

				return viewport.ViewToWorld(offsetPos);
			}
		}

		public IEnumerable<Order> Order(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			if ((mi.Button == MouseButton.Left && mi.Event == MouseInputEvent.Down) || (mi.Button == MouseButton.Right && mi.Event == MouseInputEvent.Up))
				return InnerOrder(world, mi);

			return Enumerable.Empty<Order>();
		}

		IEnumerable<Order> InnerOrder(World world, MouseInput mi)
		{
			if (mi.Button == MouseButton.Right)
			{
				world.CancelInputMode();
				yield break;
			}

			if (world.Paused || deployers.Count == 0)
				yield break;

			var topLeft = TopLeft;

			// If several actors were selected, the one closest to the chosen spot does the deploying.
			var deployer = deployers
				.Where(d => d.CanDeployAt(topLeft, true))
				.OrderBy(d => (d.Self.Location - d.UnitCellFor(topLeft)).LengthSquared)
				.ThenBy(d => d.Self.ActorID)
				.FirstOrDefault();

			if (deployer == null)
			{
				deployers[0].NotifyCannotDeploy();
				yield break;
			}

			world.CancelInputMode();

			// Idle friendly units standing in the footprint are told to step aside first.
			foreach (var o in ClearBlockersOrders(deployer, topLeft))
				yield return o;

			yield return new Order(TransformsWithPlacement.PlaceOrder, deployer.Self, Target.FromCell(world, topLeft), queued || mi.Modifiers.HasModifier(Modifiers.Shift));
		}

		IEnumerable<Order> ClearBlockersOrders(TransformsWithPlacement deployer, CPos topLeft)
		{
			var footprint = buildingInfo.Tiles(topLeft).ToArray();
			var adjacentTiles = OpenRA.Mods.Common.Util.ExpandFootprint(footprint, true).Except(footprint)
				.Where(world.Map.Contains).ToList();

			foreach (var blocker in deployer.ClearableBlockers(topLeft))
			{
				var move = blocker.TraitOrDefault<IMove>();

				CPos moveCell;
				if (move is Mobile mobile)
				{
					var availableCells = adjacentTiles.Where(t => mobile.CanEnterCell(t)).ToList();
					if (availableCells.Count == 0)
						continue;

					moveCell = blocker.ClosestCell(availableCells);
				}
				else if (move is Aircraft)
					moveCell = blocker.Location;
				else
					continue;

				yield return new Order("Move", blocker, Target.FromCell(world, moveCell), false)
				{
					SuppressVisualFeedback = true
				};
			}
		}

		void IOrderGenerator.Tick(World world)
		{
			deployers.RemoveAll(d => d.Self.IsDead || !d.Self.IsInWorld || d.IsTraitDisabled || d.IsTraitPaused);
			if (deployers.Count == 0)
			{
				world.CancelInputMode();
				return;
			}

			preview?.Tick();
		}

		void IOrderGenerator.SelectionChanged(World world, IEnumerable<Actor> selected)
		{
			if (!selected.Any(a => deployers.Any(d => d.Self == a)))
				world.CancelInputMode();
		}

		IEnumerable<IRenderable> IOrderGenerator.Render(WorldRenderer wr, World world) { yield break; }

		IEnumerable<IRenderable> IOrderGenerator.RenderAboveShroud(WorldRenderer wr, World world)
		{
			EnsurePreview(wr);

			var topLeft = TopLeft;
			var tiles = buildingInfo.Tiles(topLeft).ToArray();
			var footprint = new Dictionary<CPos, PlaceBuildingCellType>();

			if (deployers.Any(d => d.CanDeployAt(topLeft, true)))
			{
				foreach (var t in tiles)
					footprint[t] = PlaceBuildingCellType.Valid;
			}
			else
			{
				// Show which tiles are the problem. If they are all fine the actor just can't get there.
				var buildable = tiles.ToDictionary(t => t, t => deployers.Any(d => d.IsTileFree(t, true)));
				var allBuildable = buildable.Values.All(b => b);
				foreach (var t in tiles)
					footprint[t] = !allBuildable && buildable[t] ? PlaceBuildingCellType.Valid : PlaceBuildingCellType.Invalid;
			}

			return preview?.Render(wr, topLeft, footprint) ?? Enumerable.Empty<IRenderable>();
		}

		IEnumerable<IRenderable> IOrderGenerator.RenderAnnotations(WorldRenderer wr, World world)
		{
			return preview?.RenderAnnotations(wr, TopLeft) ?? Enumerable.Empty<IRenderable>();
		}

		public string GetCursor(World world, CPos cell, int2 worldPixel, MouseInput mi)
		{
			lastCell = cell;
			return worldDefaultCursor;
		}

		bool IOrderGenerator.HandleKeyPress(KeyInput e) { return false; }

		void IOrderGenerator.Deactivate() { }

		void EnsurePreview(WorldRenderer wr)
		{
			if (viewport != null)
				return;

			viewport = wr.Viewport;

			var previewGeneratorInfo = actorInfo.TraitInfoOrDefault<IPlaceBuildingPreviewGeneratorInfo>();
			if (previewGeneratorInfo == null)
				return;

			var first = deployers[0];
			var faction = actorInfo.TraitInfoOrDefault<BuildableInfo>()?.ForceFaction ?? first.Faction;
			var td = new TypeDictionary
			{
				new FactionInit(faction),
				new OwnerInit(first.Self.Owner),
			};

			foreach (var api in actorInfo.TraitInfos<IActorPreviewInitInfo>())
				foreach (var o in api.ActorPreviewInits(actorInfo, ActorPreviewType.PlaceBuilding))
					td.Add(o);

			preview = previewGeneratorInfo.CreatePreview(wr, actorInfo, td);
		}
	}
}
