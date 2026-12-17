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
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Lets the map author tune the global lighting of the map. The values are previewed live in the editor
	// and stored in the map's own rules (World: GlobalLightingPaletteEffect) so they are saved with the map.
	public class MapLightingLogic : ChromeLogic
	{
		const string TraitName = "GlobalLightingPaletteEffect";
		const string WorldKey = "World";

		readonly Map map;
		readonly GlobalLightingPaletteEffect lighting;
		readonly TerrainLighting terrainLighting;

		[ObjectCreator.UseCtor]
		public MapLightingLogic(Widget widget, World world)
		{
			map = world.Map;
			lighting = world.WorldActor.TraitOrDefault<GlobalLightingPaletteEffect>();
			terrainLighting = world.WorldActor.TraitOrDefault<TerrainLighting>();

			var button = widget.GetOrNull<ButtonWidget>("LIGHTING_BUTTON");
			var panel = widget.GetOrNull<BackgroundWidget>("LIGHTING_PANEL");
			if (button == null || panel == null)
				return;

			if (lighting == null)
			{
				button.IsDisabled = () => true;
				return;
			}

			LoadFromMap();

			button.OnClick = () => panel.Visible ^= true;
			button.IsHighlighted = () => panel.Visible;

			var close = panel.GetOrNull<ButtonWidget>("LIGHTING_CLOSE");
			if (close != null)
				close.OnClick = () => panel.Visible = false;

			Setup(panel, "AMBIENT", () => lighting.Ambient, v => lighting.Ambient = v);
			Setup(panel, "RED", () => lighting.Red, v => lighting.Red = v);
			Setup(panel, "GREEN", () => lighting.Green, v => lighting.Green = v);
			Setup(panel, "BLUE", () => lighting.Blue, v => lighting.Blue = v);

			var reset = panel.GetOrNull<ButtonWidget>("LIGHTING_RESET");
			if (reset != null)
			{
				reset.OnClick = () =>
				{
					lighting.Ambient = lighting.Red = lighting.Green = lighting.Blue = 1f;
					SaveToMap();
				};
			}
		}

		void Setup(Widget panel, string name, Func<float> get, Action<float> set)
		{
			var slider = panel.GetOrNull<SliderWidget>(name + "_SLIDER");
			if (slider != null)
			{
				slider.GetValue = get;
				slider.OnChange += v =>
				{
					// Snap to hundredths so the saved yaml stays tidy.
					set((float)Math.Round(v, 2));
					SaveToMap();
				};
			}

			var label = panel.GetOrNull<LabelWidget>(name + "_VALUE");
			if (label != null)
				label.GetText = () => get().ToString("0.00", CultureInfo.InvariantCulture);
		}

		MiniYamlNode FindTraitNode(bool create)
		{
			var rules = map.RuleDefinitions;
			var worldNode = rules.Nodes.FirstOrDefault(n => n.Key == WorldKey);
			if (worldNode == null)
			{
				if (!create)
					return null;

				worldNode = new MiniYamlNode(WorldKey, new MiniYaml(""));
				rules.Nodes.Add(worldNode);
			}

			var traitNode = worldNode.Value.Nodes.FirstOrDefault(n => n.Key == TraitName);
			if (traitNode == null && create)
			{
				traitNode = new MiniYamlNode(TraitName, new MiniYaml(""));
				worldNode.Value.Nodes.Add(traitNode);
			}

			return traitNode;
		}

		void LoadFromMap()
		{
			var node = FindTraitNode(false);
			if (node == null)
				return;

			foreach (var n in node.Value.Nodes)
			{
				if (!float.TryParse(n.Value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
					continue;

				switch (n.Key)
				{
					case "Ambient": lighting.Ambient = v; break;
					case "Red": lighting.Red = v; break;
					case "Green": lighting.Green = v; break;
					case "Blue": lighting.Blue = v; break;
				}
			}
		}

		void SaveToMap()
		{
			// Tiles that carry their own colour are tinted rather than palette-lit, so they need a refresh.
			terrainLighting?.RefreshGlobalLighting();

			var values = new (string Key, float Value)[]
			{
				("Ambient", lighting.Ambient),
				("Red", lighting.Red),
				("Green", lighting.Green),
				("Blue", lighting.Blue),
			};

			var rules = map.RuleDefinitions;
			var allDefault = values.All(v => Math.Abs(v.Value - 1f) < 0.001f);
			if (allDefault)
			{
				// Back to the default look: remove our override so the map rules stay clean.
				var existing = FindTraitNode(false);
				if (existing != null)
				{
					var worldNode = rules.Nodes.First(n => n.Key == WorldKey);
					worldNode.Value.Nodes.Remove(existing);
					if (worldNode.Value.Nodes.Count == 0 && string.IsNullOrEmpty(worldNode.Value.Value))
						rules.Nodes.Remove(worldNode);
				}

				return;
			}

			var node = FindTraitNode(true);
			node.Value.Nodes.Clear();
			foreach (var (key, value) in values)
				if (Math.Abs(value - 1f) >= 0.001f)
					node.Value.Nodes.Add(new MiniYamlNode(key, value.ToString("0.00", CultureInfo.InvariantCulture)));
		}
	}
}
