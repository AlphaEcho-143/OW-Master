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
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.Common.Widgets
{
	/// <summary>
	/// Repaints existing cliffs in the selected cliff style (the Cliff Style window). It only changes the cliff rim tiles under the brush,
	/// so the heights, ramps and everything else stay as they are; the cliff face below a rim follows its style.
	/// </summary>
	public sealed class EditorCliffReplaceBrush : IEditorBrush
	{
		readonly EditorViewportControllerWidget editorWidget;
		readonly WorldRenderer worldRenderer;
		readonly World world;
		readonly EditorElevationRuleInfo rule;
		readonly EditorActionManager editorActionManager;
		readonly EditorSelectionLayer selectionLayer;

		CliffReplaceEditorAction stroke;
		bool painting;
		CPos? lastCell;

		public EditorCliffReplaceBrush(EditorViewportControllerWidget editorWidget, WorldRenderer wr)
		{
			this.editorWidget = editorWidget;
			worldRenderer = wr;
			world = wr.World;
			rule = EditorElevation.ActiveRule(world);
			editorActionManager = world.WorldActor.Trait<EditorActionManager>();
			selectionLayer = world.WorldActor.TraitOrDefault<EditorSelectionLayer>();

			if (rule == null)
				editorWidget.SetTooltip("This tileset has no cliff rules, so there is nothing to replace.");
		}

		public bool HandleMouseInput(MouseInput mi)
		{
			if (mi.Event == MouseInputEvent.Scroll && mi.Modifiers.HasModifier(Modifiers.Alt))
			{
				EditorBrushOptions.ChangeSize(mi.Delta.Y > 0 ? 1 : -1);
				editorWidget.SetTooltip($"Brush size: {EditorBrushOptions.Size}");
				return true;
			}

			var cell = worldRenderer.Viewport.ViewToWorld(mi.Location);
			if (mi.Event == MouseInputEvent.Move || mi.Event == MouseInputEvent.Down)
				SetFootprint(cell);

			if (mi.Button == MouseButton.Right)
			{
				if (mi.Event == MouseInputEvent.Up)
				{
					editorWidget.ClearBrush();
					return true;
				}

				return false;
			}

			if (mi.Button != MouseButton.Left)
				return false;

			if (mi.Event == MouseInputEvent.Down)
			{
				painting = true;
				stroke = null;
				lastCell = null;
			}
			else if (mi.Event == MouseInputEvent.Up)
			{
				painting = false;
				stroke = null;
				lastCell = null;
				return true;
			}

			if (painting && (mi.Event == MouseInputEvent.Down || mi.Event == MouseInputEvent.Move))
				Apply(cell);

			return true;
		}

		void Apply(CPos cell)
		{
			if (rule == null)
				return;

			var map = world.Map;
			var from = lastCell ?? cell;
			lastCell = cell;

			// The style is read as the stroke begins, so it does not change half way along a drag
			var altAvailable = rule.AltRim != ushort.MaxValue;
			var target = EditorBrushOptions.CliffStyle == 1 && altAvailable ? rule.AltRim : rule.Rim;

			var cells = new List<CPos>();
			var seen = new HashSet<CPos>();
			foreach (var c in EditorBrushOptions.CellsOnLine(from, cell))
				foreach (var p in EditorBrushOptions.CellsAround(c))
					if (map.Tiles.Contains(p) && seen.Add(p))
						cells.Add(p);

			cells = EditorSymmetry.WithMirrors(map, cells);

			var changes = new List<(CPos Cell, TerrainTile Tile)>();
			foreach (var c in cells)
			{
				var current = map.Tiles[c].Type;
				if (EditorElevation.IsCliffTile(rule, current) && current != target)
					changes.Add((c, new TerrainTile(target, EditorElevation.VariantIndex(map, target, c))));
			}

			if (changes.Count == 0)
				return;

			if (stroke == null)
			{
				stroke = new CliffReplaceEditorAction(map);
				editorActionManager.Add(stroke);
			}

			stroke.Extend(changes);
		}

		void SetFootprint(CPos cell)
		{
			if (selectionLayer != null)
				selectionLayer.BrushFootprint = EditorSymmetry.WithMirrors(world.Map, EditorBrushOptions.CellsAround(cell).ToList());
		}

		public void Tick() { }

		public void Dispose()
		{
			if (selectionLayer != null)
				selectionLayer.BrushFootprint = null;
		}
	}

	// Everything replaced between pressing and releasing the button is one undo step.
	sealed class CliffReplaceEditorAction : IEditorAction
	{
		readonly Map map;
		readonly Dictionary<CPos, (TerrainTile Before, TerrainTile After)> changes = new();

		public string Text => $"Replaced cliffs on {changes.Count} cells";

		public CliffReplaceEditorAction(Map map)
		{
			this.map = map;
		}

		public void Execute()
		{
			Do();
		}

		// Called as the stroke continues; the new cells are changed immediately.
		public void Extend(IEnumerable<(CPos Cell, TerrainTile Tile)> cells)
		{
			foreach (var (cell, tile) in cells)
			{
				var before = changes.TryGetValue(cell, out var existing) ? existing.Before : map.Tiles[cell];
				changes[cell] = (before, tile);
				map.Tiles[cell] = tile;
			}
		}

		public void Do()
		{
			foreach (var kv in changes)
				map.Tiles[kv.Key] = kv.Value.After;
		}

		public void Undo()
		{
			foreach (var kv in changes)
				map.Tiles[kv.Key] = kv.Value.Before;
		}
	}
}
