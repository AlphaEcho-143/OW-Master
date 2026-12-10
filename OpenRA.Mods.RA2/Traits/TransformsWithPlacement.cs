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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Orders;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Mods.RA2.Orders;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Like Transforms, but deploying lets the player choose where the new actor goes using the building placement preview. " +
		"The actor then moves to the chosen spot and transforms. Use instead of Transforms, not alongside it. " +
		"If IntoActor is not a building this behaves exactly like Transforms.")]
	public class TransformsWithPlacementInfo : TransformsInfo
	{
		public override object Create(ActorInitializer init) { return new TransformsWithPlacement(init, this); }
	}

	public class TransformsWithPlacement : Transforms, IIssueOrder, IResolveOrder, IOrderVoice, IIssueDeployOrder
	{
		public const string BeginOrder = "BeginTransformPlacement";
		public const string PlaceOrder = "TransformAtCell";

		public readonly Actor Self;
		public readonly ActorInfo IntoActorInfo;
		public readonly BuildingInfo IntoBuildingInfo;
		public readonly string Faction;

		IPositionable positionable;

		public TransformsWithPlacement(ActorInitializer init, TransformsWithPlacementInfo info)
			: base(init, info)
		{
			Self = init.Self;
			IntoActorInfo = Self.World.Map.Rules.Actors[info.IntoActor];
			IntoBuildingInfo = IntoActorInfo.TraitInfoOrDefault<BuildingInfo>();
			Faction = init.GetValue<FactionInit, string>(Self.Owner.Faction.InternalName);
		}

		/// <summary>The cell the actor has to stand on for the transformed actor's footprint to start at buildingTopLeft.</summary>
		public CPos UnitCellFor(CPos buildingTopLeft)
		{
			return buildingTopLeft - Info.Offset;
		}

		/// <summary>Whether the actor can stand on the cell it would deploy from (ignores whether the footprint is free).</summary>
		public bool CanReachCell(CPos buildingTopLeft)
		{
			var cell = UnitCellFor(buildingTopLeft);
			if (!Self.World.Map.Contains(cell))
				return false;

			positionable ??= Self.TraitOrDefault<IPositionable>();
			return positionable == null || positionable.CanEnterCell(cell, Self, BlockedByActor.Immovable);
		}

		/// <summary>Whether the actor could move to and deploy at a spot where the new building's footprint starts at buildingTopLeft.</summary>
		public bool CanDeployAt(CPos buildingTopLeft)
		{
			if (IsTraitPaused || IsTraitDisabled || IntoBuildingInfo == null)
				return false;

			return CanReachCell(buildingTopLeft)
				&& Self.World.CanPlaceBuilding(buildingTopLeft, IntoActorInfo, IntoBuildingInfo, Self);
		}

		public void NotifyCannotDeploy()
		{
			foreach (var s in Info.NoTransformSounds)
				Game.Sound.PlayToPlayer(SoundType.World, Self.Owner, s);

			Game.Sound.PlayNotification(Self.World.Map.Rules, Self.Owner, "Speech", Info.NoTransformNotification, Self.Owner.Faction.InternalName);
			TextNotificationsManager.AddTransientLine(Info.NoTransformTextNotification, Self.Owner);
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders
		{
			get
			{
				if (IsTraitDisabled)
					yield break;

				if (IntoBuildingInfo != null)
					yield return new DeployOrderTargeter(BeginOrder, 5, () => Info.DeployCursor);
				else
					yield return new DeployOrderTargeter("DeployTransform", 5, () => CanDeploy() ? Info.DeployCursor : Info.DeployBlockedCursor);
			}
		}

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			if (order.OrderID == BeginOrder)
			{
				BeginPlacement(queued);

				// The order itself does nothing; the placement happens when the player picks a spot.
				return new Order(BeginOrder, self, queued);
			}

			if (order.OrderID == "DeployTransform")
				return new Order(order.OrderID, self, queued);

			return null;
		}

		Order IIssueDeployOrder.IssueDeployOrder(Actor self, bool queued)
		{
			if (IntoBuildingInfo == null)
				return new Order("DeployTransform", self, queued);

			BeginPlacement(queued);
			return null;
		}

		bool IIssueDeployOrder.CanIssueDeployOrder(Actor self, bool queued)
		{
			return !IsTraitPaused && !IsTraitDisabled;
		}

		void BeginPlacement(bool queued)
		{
			var world = Self.World;
			if (world.OrderGenerator is TransformPlacementOrderGenerator existing)
				existing.AddDeployer(this);
			else
				world.OrderGenerator = new TransformPlacementOrderGenerator(this, queued);
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (IsTraitPaused || IsTraitDisabled)
				return;

			if (order.OrderString == PlaceOrder)
			{
				var topLeft = self.World.Map.CellContaining(order.Target.CenterPosition);
				if (!CanDeployAt(topLeft))
				{
					if (!order.Queued)
						NotifyCannotDeploy();

					return;
				}

				self.QueueActivity(order.Queued, new MoveAndTransform(self, this, UnitCellFor(topLeft)));
				self.ShowTargetLines();
			}
			else
			{
				// "DeployTransform": deploy in place, e.g. when ordered by the AI or a script.
				base.ResolveOrder(self, order);
			}
		}

		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			return order.OrderString == PlaceOrder ? Info.Voice : base.VoicePhraseForOrder(self, order);
		}
	}
}
