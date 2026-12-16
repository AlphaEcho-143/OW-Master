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
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.Common.Widgets
{
	/// <summary>
	/// Paints terrain height (raise, lower, level to the first click, or set a plateau to a chosen height),
	/// and places ramps. Cliff walls are added around height changes when auto cliffs is on.
	/// </summary>
	public sealed class EditorHeightBrush : IEditorBrush
	{
		public readonly BrushMode Mode;

		readonly EditorViewportControllerWidget editorWidget;
		readonly WorldRenderer worldRenderer;
		readonly World world;
		readonly Map map;
		readonly EditorActionManager editorActionManager;
		readonly EditorSelectionLayer selectionLayer;

		// A stroke is everything done between pressing and releasing the button, and is one undo step.
		ElevationStrokeEditorAction stroke;
		readonly HashSet<CPos> touched = new();
		bool painting;
		CPos? lastCell;
		byte targetHeight;

		public EditorHeightBrush(EditorViewportControllerWidget editorWidget, BrushMode mode, WorldRenderer wr)
		{
			this.editorWidget = editorWidget;
			Mode = mode;
			worldRenderer = wr;
			world = wr.World;
			map = wr.World.Map;
			editorActionManager = wr.World.WorldActor.Trait<EditorActionManager>();
			selectionLayer = wr.World.WorldActor.TraitOrDefault<EditorSelectionLayer>();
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
				touched.Clear();

				// Level copies the height under the first click, Plateau uses the height chosen in the brush options
				targetHeight = Mode == BrushMode.Plateau
					? (byte)EditorBrushOptions.Level
					: map.Height.Contains(cell) ? map.Height[cell] : (byte)0;
			}
			else if (mi.Event == MouseInputEvent.Up)
			{
				painting = false;
				stroke = null;
				lastCell = null;
				touched.Clear();
				return true;
			}

			if (painting && (mi.Event == MouseInputEvent.Down || mi.Event == MouseInputEvent.Move))
				Apply(cell);

			return true;
		}

		void Apply(CPos cell)
		{
			var from = lastCell ?? cell;
			lastCell = cell;

			var painted = new List<CPos>();
			foreach (var c in EditorBrushOptions.CellsOnLine(from, cell))
				foreach (var p in EditorBrushOptions.CellsAround(c))
					if (map.Height.Contains(p) && touched.Add(p))
						painted.Add(p);

			if (painted.Count == 0)
				return;

			var changes = Mode == BrushMode.Ramp ? RampChanges(painted) : HeightChanges(painted);
			if (changes.Count > 0)
				Record(changes);

			// Cliffs are worked out from the heights as they are now, after the changes above were applied
			if (EditorBrushOptions.AutoCliffs && (changes.Count > 0 || Mode == BrushMode.Ramp))
			{
				var cliffs = new List<ElevationChange>();
				foreach (var (c, t) in EditorElevation.CliffFixups(world, painted))
					cliffs.Add(new ElevationChange(c, map.Tiles[c], new TerrainTile(t, 0), map.Height[c], map.Height[c]));

				if (cliffs.Count > 0)
					Record(cliffs);
			}
		}

		List<ElevationChange> HeightChanges(List<CPos> painted)
		{
			var changes = new List<ElevationChange>();
			foreach (var p in painted)
			{
				var old = map.Height[p];
				var target = Mode switch
				{
					BrushMode.Raise => (byte)(old + 1).Clamp(0, map.Grid.MaximumTerrainHeight),
					BrushMode.Lower => (byte)(old - 1).Clamp(0, map.Grid.MaximumTerrainHeight),
					_ => targetHeight,
				};

				if (target != old)
					changes.Add(new ElevationChange(p, map.Tiles[p], map.Tiles[p], old, target));
			}

			return changes;
		}

		List<ElevationChange> RampChanges(List<CPos> painted)
		{
			var changes = new List<ElevationChange>();
			var rule = EditorElevation.ActiveRule(world);
			if (rule == null)
			{
				editorWidget.SetTooltip("This tileset has no EditorElevationRule, so there are no ramps to place.");
				return changes;
			}

			// Painting on the cliff itself (its top edge or its wall) puts the ramp on the low cell just beyond it
			var targets = new List<CPos>();
			var seen = new HashSet<CPos>();
			foreach (var painted0 in painted)
			{
				var cell = painted0;
				if (EditorElevation.RampFor(world, rule, cell) == null && !EditorElevation.IsRamp(rule, map.Tiles[cell].Type))
				{
					var beyond = EditorElevation.RampCellBeyond(world, rule, cell);
					if (beyond != null)
						cell = beyond.Value;
				}

				if (seen.Add(cell))
					targets.Add(cell);
			}

			var misses = 0;
			foreach (var p in targets)
			{
				var current = map.Tiles[p];
				var ramp = EditorElevation.RampFor(world, rule, p);
				Log.Write("debug", $"Editor ramp brush: cell {p} height {map.Height[p]} tile {current.Type} -> " +
					(ramp != null ? $"ramp {ramp.Value}" : "no ramp fits"));
				if (ramp != null)
				{
					if (current.Type != ramp.Value)
						changes.Add(new ElevationChange(p, current, new TerrainTile(ramp.Value, 0), map.Height[p], map.Height[p]));
				}
				else if (EditorElevation.IsRamp(rule, current.Type))
				{
					// Nothing is higher beside it any more, so turn the ramp back into flat ground
					changes.Add(new ElevationChange(p, current, new TerrainTile(rule.Base, 0), map.Height[p], map.Height[p]));
				}
				else
					misses++;
			}

			if (misses > 0 && changes.Count == 0)
				editorWidget.SetTooltip("No ramp fits there: a ramp goes on a cell with a neighbour exactly one step higher, and the cell can be at most two steps above its east and south neighbours.");

			return changes;
		}

		void Record(List<ElevationChange> changes)
		{
			if (stroke == null)
			{
				stroke = new ElevationStrokeEditorAction(map, Mode);
				editorActionManager.Add(stroke);
			}

			stroke.Extend(changes);
		}

		void SetFootprint(CPos cell)
		{
			if (selectionLayer != null)
				selectionLayer.BrushFootprint = new List<CPos>(EditorBrushOptions.CellsAround(cell));
		}

		public void Tick() { }

		public void Dispose()
		{
			if (selectionLayer != null)
				selectionLayer.BrushFootprint = null;
		}
	}

	readonly struct ElevationChange
	{
		public readonly CPos Cell;
		public readonly TerrainTile OldTile;
		public readonly TerrainTile NewTile;
		public readonly byte OldHeight;
		public readonly byte NewHeight;

		public ElevationChange(CPos cell, TerrainTile oldTile, TerrainTile newTile, byte oldHeight, byte newHeight)
		{
			Cell = cell;
			OldTile = oldTile;
			NewTile = newTile;
			OldHeight = oldHeight;
			NewHeight = newHeight;
		}
	}

	// One undo step for a whole stroke: every height and tile change, in order. A cell can appear more than once
	// (its height changes, then a cliff tile is placed on it), so undo walks the list backwards.
	sealed class ElevationStrokeEditorAction : IEditorAction
	{
		readonly Map map;
		readonly BrushMode mode;
		readonly List<ElevationChange> changes = new();

		public string Text => $"{mode} terrain ({changes.Count} changes)";

		public ElevationStrokeEditorAction(Map map, BrushMode mode)
		{
			this.map = map;
			this.mode = mode;
		}

		public void Execute()
		{
			Do();
		}

		// Called while the stroke continues; the new changes are applied immediately.
		public void Extend(List<ElevationChange> more)
		{
			foreach (var c in more)
				Apply(c);

			changes.AddRange(more);
		}

		void Apply(ElevationChange c)
		{
			map.Tiles[c.Cell] = c.NewTile;
			map.Height[c.Cell] = c.NewHeight;
		}

		public void Do()
		{
			foreach (var c in changes)
				Apply(c);
		}

		public void Undo()
		{
			for (var i = changes.Count - 1; i >= 0; i--)
			{
				map.Tiles[changes[i].Cell] = changes[i].OldTile;
				map.Height[changes[i].Cell] = changes[i].OldHeight;
			}
		}
	}
}
