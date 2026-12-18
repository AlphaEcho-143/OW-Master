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
	/// Paints or erases roads with the brush size and shape from the options box (and the mirror toggles).
	/// The road cells are kept by the RoadLayer, which picks the tile that joins each cell to its neighbours,
	/// so the same road runs over flat ground and over ramps.
	/// </summary>
	public sealed class EditorRoadBrush : IEditorBrush
	{
		public readonly bool Erase;
		public readonly RoadKind Kind;

		readonly EditorViewportControllerWidget editorWidget;
		readonly WorldRenderer worldRenderer;
		readonly World world;
		readonly RoadLayer roads;
		readonly EditorActionManager editorActionManager;
		readonly EditorSelectionLayer selectionLayer;

		RoadStrokeEditorAction stroke;
		bool painting;
		CPos? lastCell;

		public EditorRoadBrush(EditorViewportControllerWidget editorWidget, bool erase, WorldRenderer wr)
		{
			this.editorWidget = editorWidget;
			Erase = erase;
			worldRenderer = wr;
			world = wr.World;
			roads = world.WorldActor.TraitOrDefault<RoadLayer>();
			editorActionManager = world.WorldActor.Trait<EditorActionManager>();
			selectionLayer = world.WorldActor.TraitOrDefault<EditorSelectionLayer>();

			Kind = EditorBrushOptions.WideRoads ? RoadKind.Wide : RoadKind.Narrow;

			if (roads == null || !roads.Enabled)
				editorWidget.SetTooltip("This tileset has no road tiles, so there is nothing to paint.");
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
			if (roads == null || !roads.Enabled)
				return;

			var map = world.Map;
			var from = lastCell ?? cell;
			lastCell = cell;

			var cells = new List<CPos>();
			var seen = new HashSet<CPos>();
			foreach (var c in EditorBrushOptions.CellsOnLine(from, cell))
				foreach (var p in EditorBrushOptions.CellsAround(c))
					if (map.Tiles.Contains(p) && seen.Add(p))
						cells.Add(p);

			cells = EditorSymmetry.WithMirrors(map, cells);

			if (stroke == null)
			{
				stroke = new RoadStrokeEditorAction(roads, Erase ? RoadKind.None : Kind);
				editorActionManager.Add(stroke);
			}

			stroke.Extend(cells);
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

	// Everything painted between pressing and releasing the button is one undo step.
	sealed class RoadStrokeEditorAction : IEditorAction
	{
		readonly RoadLayer roads;
		readonly RoadKind kind;
		readonly Dictionary<CPos, RoadKind> before = new();

		public string Text => kind == RoadKind.None ? $"Erased road from {before.Count} cells" : $"Painted {(kind == RoadKind.Wide ? "wide " : "")}road on {before.Count} cells";

		public RoadStrokeEditorAction(RoadLayer roads, RoadKind kind)
		{
			this.roads = roads;
			this.kind = kind;
		}

		public void Execute()
		{
			Do();
		}

		// Called as the stroke continues; the new cells are changed immediately.
		public void Extend(IEnumerable<CPos> cells)
		{
			var fresh = new List<CPos>();
			foreach (var c in cells)
			{
				if (before.ContainsKey(c))
					continue;

				var had = roads.KindAt(c);
				before[c] = had;
				if (had != kind)
					fresh.Add(c);
			}

			roads.Set(fresh, kind);
		}

		public void Do()
		{
			roads.Set(before.Keys.ToList(), kind);
		}

		public void Undo()
		{
			foreach (var group in before.GroupBy(kv => kv.Value))
				roads.Set(group.Select(kv => kv.Key).ToList(), group.Key);
		}
	}
}
