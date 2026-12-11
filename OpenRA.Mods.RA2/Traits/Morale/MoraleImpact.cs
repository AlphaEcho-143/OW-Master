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

using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("When this actor dies, reduces the morale of nearby actors that have the Morale trait.")]
	public class MoraleImpactInfo : ConditionalTraitInfo
	{
		[Desc("Actors within this range of the dying actor are affected.")]
		public readonly WDist Range = WDist.FromCells(6);

		[Desc("Morale removed from each affected actor. Give valuable units (veterans, officers) a larger value.")]
		public readonly int Amount = 20;

		[Desc("Relationship (from the dying actor's owner) that an affected actor's owner must have.")]
		public readonly PlayerRelationship ValidRelationships = PlayerRelationship.Ally;

		public override object Create(ActorInitializer init) { return new MoraleImpact(this); }
	}

	public class MoraleImpact : ConditionalTrait<MoraleImpactInfo>, INotifyKilled
	{
		public MoraleImpact(MoraleImpactInfo info)
			: base(info) { }

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (IsTraitDisabled)
				return;

			foreach (var a in self.World.FindActorsInCircle(self.CenterPosition, Info.Range))
			{
				if (a == self || a.IsDead || !a.IsInWorld)
					continue;

				if (!Info.ValidRelationships.HasRelationship(self.Owner.RelationshipWith(a.Owner)))
					continue;

				foreach (var morale in a.TraitsImplementing<Morale>())
					morale.ReduceMorale(Info.Amount);
			}
		}
	}
}
