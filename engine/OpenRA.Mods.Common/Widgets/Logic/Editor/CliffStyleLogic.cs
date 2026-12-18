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
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// The Cliff Style button opens a small window with a picture of each cliff style; picking one sets the style the elevation tools
	// and the cliff replace brush use, and closes the window.
	public class CliffStyleLogic : ChromeLogic
	{
		readonly BackgroundWidget panel;

		[ObjectCreator.UseCtor]
		public CliffStyleLogic(Widget widget, World world)
		{
			var button = widget.GetOrNull<ButtonWidget>("CLIFF_STYLE_BUTTON");
			panel = widget.GetOrNull<BackgroundWidget>("CLIFF_STYLE_PANEL");
			if (button == null || panel == null)
				return;

			var rule = EditorElevation.ActiveRule(world);
			var hasAlt = rule != null && rule.AltRim != ushort.MaxValue;

			button.OnClick = () => panel.Visible ^= true;
			button.IsHighlighted = () => panel.Visible;

			SetupStyle("STYLE_STANDARD", 0, true);
			SetupStyle("STYLE_ALTERNATE", 1, hasAlt);

			var close = panel.GetOrNull<ButtonWidget>("CLIFF_STYLE_CLOSE");
			if (close != null)
				close.OnClick = () => panel.Visible = false;
		}

		void SetupStyle(string id, int style, bool available)
		{
			var button = panel.GetOrNull<ButtonWidget>(id);
			if (button == null)
				return;

			button.IsDisabled = () => !available;
			button.IsHighlighted = () => EditorBrushOptions.CliffStyle == style;
			button.OnClick = () =>
			{
				EditorBrushOptions.CliffStyle = style;
				panel.Visible = false;
			};
		}
	}
}
