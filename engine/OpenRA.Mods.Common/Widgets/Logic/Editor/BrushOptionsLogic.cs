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

using OpenRA.Graphics;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Drives the brush options box under the editor's tile list: size, shape and what the brush paints.
	public class BrushOptionsLogic : ChromeLogic
	{
		readonly EditorViewportControllerWidget editor;
		readonly WorldRenderer worldRenderer;

		[ObjectCreator.UseCtor]
		public BrushOptionsLogic(Widget widget, WorldRenderer worldRenderer)
		{
			this.worldRenderer = worldRenderer;

			// This widget sits in TILE_WIDGETS, which is a sibling of the editor viewport's parent chain
			editor = widget.Parent.Parent.Get<EditorViewportControllerWidget>("MAP_EDITOR");

			widget.Get<LabelWidget>("SIZE_VALUE").GetText = () => EditorBrushOptions.Size.ToString();
			widget.Get<ButtonWidget>("SIZE_DOWN").OnClick = () => EditorBrushOptions.ChangeSize(-1);
			widget.Get<ButtonWidget>("SIZE_UP").OnClick = () => EditorBrushOptions.ChangeSize(1);

			SetupShape(widget, "SHAPE_SQUARE", BrushShape.Square);
			SetupShape(widget, "SHAPE_CIRCLE", BrushShape.Circle);
			SetupShape(widget, "SHAPE_DIAMOND", BrushShape.Diamond);

			var autoEdges = widget.Get<ButtonWidget>("AUTO_EDGES");
			autoEdges.IsHighlighted = () => EditorBrushOptions.AutoEdges;
			autoEdges.OnClick = () => EditorBrushOptions.AutoEdges ^= true;

			SetupMode(widget, "MODE_TERRAIN", BrushMode.Terrain);
			SetupMode(widget, "MODE_RAISE", BrushMode.Raise);
			SetupMode(widget, "MODE_LOWER", BrushMode.Lower);
			SetupMode(widget, "MODE_LEVEL", BrushMode.Level);
			SetupMode(widget, "MODE_PLATEAU", BrushMode.Plateau);
			SetupMode(widget, "MODE_SMOOTH", BrushMode.Smooth);
			SetupMode(widget, "MODE_RAMP", BrushMode.Ramp);

			widget.Get<LabelWidget>("LEVEL_VALUE").GetText = () => EditorBrushOptions.Level.ToString();
			widget.Get<ButtonWidget>("LEVEL_DOWN").OnClick = () => EditorBrushOptions.ChangeLevel(-1);
			widget.Get<ButtonWidget>("LEVEL_UP").OnClick = () => EditorBrushOptions.ChangeLevel(1);

			var autoCliffs = widget.Get<ButtonWidget>("AUTO_CLIFFS");
			autoCliffs.IsHighlighted = () => EditorBrushOptions.AutoCliffs;
			autoCliffs.OnClick = () => EditorBrushOptions.AutoCliffs ^= true;

			var altCliffs = widget.Get<ButtonWidget>("ALT_CLIFFS");
			altCliffs.IsHighlighted = () => EditorBrushOptions.AltCliffs;
			altCliffs.OnClick = () => EditorBrushOptions.AltCliffs ^= true;

			var roadPaint = widget.Get<ButtonWidget>("MODE_ROAD");
			roadPaint.IsHighlighted = () => editor.CurrentBrush is EditorRoadBrush road && !road.Erase;
			roadPaint.OnClick = () => editor.SetBrush(new EditorRoadBrush(editor, false, worldRenderer));

			var roadErase = widget.Get<ButtonWidget>("MODE_ROAD_ERASE");
			roadErase.IsHighlighted = () => editor.CurrentBrush is EditorRoadBrush road && road.Erase;
			roadErase.OnClick = () => editor.SetBrush(new EditorRoadBrush(editor, true, worldRenderer));
		}

		static void SetupShape(Widget widget, string id, BrushShape shape)
		{
			var button = widget.Get<ButtonWidget>(id);
			button.IsHighlighted = () => EditorBrushOptions.Shape == shape;
			button.OnClick = () => EditorBrushOptions.Shape = shape;
		}

		void SetupMode(Widget widget, string id, BrushMode mode)
		{
			var button = widget.Get<ButtonWidget>(id);
			button.IsHighlighted = () => mode == BrushMode.Terrain
				? editor.CurrentBrush is not EditorHeightBrush && editor.CurrentBrush is not EditorRoadBrush
				: editor.CurrentBrush is EditorHeightBrush height && height.Mode == mode;

			button.OnClick = () =>
			{
				// Terrain mode hands the brush back to the tile list: pick a tile to paint with it
				if (mode == BrushMode.Terrain)
					editor.ClearBrush();
				else
					editor.SetBrush(new EditorHeightBrush(editor, mode, worldRenderer));
			};
		}
	}
}
