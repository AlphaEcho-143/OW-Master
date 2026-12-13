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

namespace OpenRA.Mods.Common.Traits
{
	[Desc("Damage taken depends on which side of the hull a shot comes from.",
		"Applied by damage warheads, after Versus. Top-attack warheads always use the rear value.")]
	public class DirectionalArmorInfo : ConditionalTraitInfo, IRulesetLoaded
	{
		[FieldLoader.Require]
		[Desc("Damage taken in percent from the front, the sides and the rear, in that order. Lower is better armor.",
			"Example: Modifiers: 60, 100, 150")]
		public readonly int[] Modifiers = null;

		[Desc("Width of the front arc, centered on the hull facing. 256 is 90 degrees.")]
		public readonly WAngle FrontArc = new(256);

		[Desc("Width of the rear arc, centered on the back of the hull. 256 is 90 degrees.")]
		public readonly WAngle RearArc = new(256);

		public override object Create(ActorInitializer init) { return new DirectionalArmor(this); }

		void IRulesetLoaded<ActorInfo>.RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			if (Modifiers == null || Modifiers.Length != 3)
				throw new YamlException("DirectionalArmor.Modifiers needs exactly three values: front, sides, rear.");

			if (FrontArc.Angle + RearArc.Angle > 1024)
				throw new YamlException("DirectionalArmor.FrontArc and RearArc together cannot be wider than 1024.");
		}
	}

	public class DirectionalArmor : ConditionalTrait<DirectionalArmorInfo>
	{
		// Shots from closer than this have no meaningful direction
		const int MinimumDistanceSquared = 256 * 256;

		public DirectionalArmor(DirectionalArmorInfo info)
			: base(info) { }

		/// <summary>
		/// Percentage of damage taken from a shot fired from <paramref name="source"/>.
		/// Without a usable source position, or without a facing, no modifier (100) is applied.
		/// Shots from almost on top of the target use the sides value.
		/// </summary>
		public static int GetModifier(Actor victim, WPos? source, bool topAttack)
		{
			var result = 100;
			IFacing facing = null;
			var facingLoaded = false;

			foreach (var da in victim.TraitsImplementing<DirectionalArmor>())
			{
				if (da.IsTraitDisabled)
					continue;

				int percent;
				if (topAttack)
					percent = da.Info.Modifiers[2];
				else
				{
					if (!facingLoaded)
					{
						facing = victim.TraitOrDefault<IFacing>();
						facingLoaded = true;
					}

					if (facing == null || !source.HasValue)
						continue;

					percent = da.Info.Modifiers[da.Facet(victim, facing, source.Value)];
				}

				result = result * percent / 100;
			}

			return result;
		}

		// 0 = front, 1 = sides, 2 = rear. Returns sides when the direction is undefined.
		int Facet(Actor victim, IFacing facing, WPos source)
		{
			var delta = source - victim.CenterPosition;
			var flat = new WVec(delta.X, delta.Y, 0);
			if (flat.HorizontalLengthSquared < MinimumDistanceSquared)
				return 1;

			var difference = (flat.Yaw - facing.Facing).Angle;
			var deviation = difference > 512 ? 1024 - difference : difference;

			if (deviation * 2 <= Info.FrontArc.Angle)
				return 0;

			if ((512 - deviation) * 2 <= Info.RearArc.Angle)
				return 2;

			return 1;
		}
	}
}
