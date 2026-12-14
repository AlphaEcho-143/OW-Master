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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Adds an ability button to the selection info panel. Add one per ability, e.g. PanelAbility@deploy.")]
	public class PanelAbilityInfo : ConditionalTraitInfo
	{
		[Desc("Button position in the panel, 1 to 6. The same number picks the hotkey (PanelAbility1 to PanelAbility6).")]
		public readonly int Slot = 1;

		[Desc("Name shown in the panel's hint line.")]
		public readonly string Name = "";

		[Desc("Short text drawn on the button.")]
		public readonly string Label = "";

		[Desc("Description shown in the panel's hint line while hovering the button.")]
		public readonly string Description = "";

		[Desc("Order issued to each selected unit of this type when the button is used. " +
			"It has to be an order the unit already understands and that needs no target, such as DeployTransform or GrantConditionOnDeploy.")]
		public readonly string Order = null;

		[Desc("Name of an actor whose build palette cameo is drawn on the button. Leave empty for a text-only button.")]
		public readonly string IconActor = null;

		[Desc("Draw the button highlighted while this condition is active on the unit.")]
		public readonly string ActiveCondition = null;

		public override object Create(ActorInitializer init) { return new PanelAbility(init.Self, this); }
	}

	public class PanelAbility : ConditionalTrait<PanelAbilityInfo>
	{
		bool active;

		public PanelAbility(Actor self, PanelAbilityInfo info)
			: base(info) { }

		public bool IsActive => active;

		public override IEnumerable<VariableObserver> GetVariableObservers()
		{
			foreach (var observer in base.GetVariableObservers())
				yield return observer;

			if (!string.IsNullOrEmpty(Info.ActiveCondition))
				yield return new VariableObserver(ActiveChanged, new[] { Info.ActiveCondition });
		}

		void ActiveChanged(Actor self, IReadOnlyDictionary<string, int> conditions)
		{
			active = conditions.TryGetValue(Info.ActiveCondition, out var count) && count > 0;
		}
	}
}
