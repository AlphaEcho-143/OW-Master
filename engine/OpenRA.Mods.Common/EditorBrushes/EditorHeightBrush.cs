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
	/// <summary>Paints terrain height: raise or lower cells by one step, or level them to the height under the first click.</summary>
	public sealed class EditorHeightBrush : IEditorBrush
	{
		public readonly BrushMode Mode;

		readonly EditorViewportControllerWidget editorWidget;
		readonly WorldRenderer worldRenderer;
		readonly Map map;
		readonly EditorActionManager editorActionManager;
		readonly EditorSelectionLayer selectionLayer;

		// A stroke is everything done between pressing and releasing the button, and is one undo step.
		HeightStrokeEditorAction stroke;
		readonly HashSet<CPos> touched = new();
		bool painting;
		CPos? lastCell;
		byte levelHeight;

		public EditorHeightBrush(EditorViewportControllerWidget editorWidget, BrushMode mode, WorldRenderer wr)
		{
			this.editorWidget = editorWidget;
			Mode = mode;
			worldRenderer = wr;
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
				levelHeight = map.Height.Contains(cell) ? map.Height[cell] : (byte)0;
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

			var changes = new List<(CPos Cell, byte Old, byte New)>();
			foreach (var c in EditorBrushOptions.CellsOnLine(from, cell))
			{
				foreach (var p in EditorBrushOptions.CellsAround(c))
				{
					if (!map.Height.Contains(p) || !touched.Add(p))
						continue;

					var old = map.Height[p];
					var target = Mode switch
					{
						BrushMode.Raise => (byte)(old + 1).Clamp(0, map.Grid.MaximumTerrainHeight),
						BrushMode.Lower => (byte)(old - 1).Clamp(0, map.Grid.MaximumTerrainHeight),
						_ => levelHeight,
					};

					if (target != old)
						changes.Add((p, old, target));
				}
			}

			if (changes.Count == 0)
				return;

			if (stroke == null)
			{
				stroke = new HeightStrokeEditorAction(map, Mode, changes);
				editorActionManager.Add(stroke);
			}
			else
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

	sealed class HeightStrokeEditorAction : IEditorAction
	{
		readonly Map map;
		readonly BrushMode mode;
		readonly List<(CPos Cell, byte Old, byte New)> changes;

		public string Text => $"{mode} terrain height ({changes.Count} cells)";

		public HeightStrokeEditorAction(Map map, BrushMode mode, List<(CPos Cell, byte Old, byte New)> changes)
		{
			this.map = map;
			this.mode = mode;
			this.changes = new List<(CPos, byte, byte)>(changes);
		}

		public void Execute()
		{
			Do();
		}

		// Called while the stroke continues; the new cells are applied immediately.
		public void Extend(List<(CPos Cell, byte Old, byte New)> more)
		{
			foreach (var c in more)
				map.Height[c.Cell] = c.New;

			changes.AddRange(more);
		}

		public void Do()
		{
			foreach (var c in changes)
				map.Height[c.Cell] = c.New;
		}

		public void Undo()
		{
			for (var i = changes.Count - 1; i >= 0; i--)
				map.Height[changes[i].Cell] = changes[i].Old;
		}
	}
}
