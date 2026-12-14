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

using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Grants a condition when it receives its order, and takes the condition away from the other instances in the same Group. " +
		"Use it for modes the player picks between, such as the selection info panel's weapon buttons.")]
	public class GrantConditionOnOrderInfo : TraitInfo
	{
		[FieldLoader.Require]
		[Desc("Order string that switches this mode on. The selection panel's PanelAbility issues it.")]
		public readonly string Order = null;

		[FieldLoader.Require]
		[GrantedConditionReference]
		[Desc("Condition granted while this mode is on.")]
		public readonly string Condition = null;

		[Desc("Instances sharing a group are mutually exclusive.")]
		public readonly string Group = "";

		[Desc("Start with this mode on.")]
		public readonly bool InitialActive = false;

		public override object Create(ActorInitializer init) { return new GrantConditionOnOrder(this); }
	}

	public class GrantConditionOnOrder : IResolveOrder, INotifyCreated
	{
		readonly GrantConditionOnOrderInfo info;
		int token = Actor.InvalidConditionToken;

		public GrantConditionOnOrder(GrantConditionOnOrderInfo info)
		{
			this.info = info;
		}

		public bool IsActive => token != Actor.InvalidConditionToken;

		void INotifyCreated.Created(Actor self)
		{
			if (info.InitialActive)
				Activate(self);
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != info.Order)
				return;

			foreach (var other in self.TraitsImplementing<GrantConditionOnOrder>())
				if (other != this && other.info.Group == info.Group)
					other.Deactivate(self);

			Activate(self);
		}

		void Activate(Actor self)
		{
			if (token == Actor.InvalidConditionToken)
				token = self.GrantCondition(info.Condition);
		}

		void Deactivate(Actor self)
		{
			if (token != Actor.InvalidConditionToken)
				token = self.RevokeCondition(token);
		}
	}
}
