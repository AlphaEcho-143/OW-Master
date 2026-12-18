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
			var cursorPx = worldRenderer.Viewport.ViewToWorldPx(mi.Location);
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
				Apply(cell, cursorPx);

			return true;
		}

		void Apply(CPos cell, int2 cursorWorldPx)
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

			// A tall cliff face hangs far below its rim tile, so a click on the face has to reach the rim above it
			foreach (var r in RimsUnderCursor(cursorWorldPx))
				if (seen.Add(r))
					cells.Add(r);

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

		// Rim cells whose cliff face is drawn under the cursor. The face is a quad hanging from the rim cell's lower edges down to the
		// lower neighbour, so the test is made on the screen, the way the face is drawn.
		IEnumerable<CPos> RimsUnderCursor(int2 px)
		{
			if (rule == null)
				yield break;

			var map = world.Map;
			var centre = worldRenderer.Viewport.ViewToWorld(worldRenderer.Viewport.WorldToViewPx(px));
			var reach = 40;
			var p = new float2(px.X, px.Y);

			for (var dy = -reach; dy <= 4; dy++)
			{
				for (var dx = -reach; dx <= 4; dx++)
				{
					var r = new CPos(centre.X + dx, centre.Y + dy);
					if (!map.Tiles.Contains(r) || !map.Height.Contains(r) || !EditorElevation.IsCliffTile(rule, map.Tiles[r].Type))
						continue;

					if (FaceCovers(r, new CVec(1, 0), 1, 2, p) || FaceCovers(r, new CVec(0, 1), 3, 2, p))
						yield return r;
				}
			}
		}

		bool FaceCovers(CPos cell, CVec dir, int cornerA, int cornerB, float2 p)
		{
			var map = world.Map;
			var n = cell + dir;
			if (!map.Height.Contains(n))
				return false;

			var ramp = map.Grid.Ramps[map.Ramp[cell]];
			var nRamp = map.Grid.Ramps[map.Ramp[n]];

			// The neighbour's corners that meet this cell's edge: east meets its top and left, south its top and right
			const int nA = 0;
			var nB = dir.X == 1 ? 3 : 1;
			var dropA = System.Math.Max(0, StepZ * map.Height[cell] + ramp.Corners[cornerA].Z - (StepZ * map.Height[n] + nRamp.Corners[nA].Z));
			var dropB = System.Math.Max(0, StepZ * map.Height[cell] + ramp.Corners[cornerB].Z - (StepZ * map.Height[n] + nRamp.Corners[nB].Z));

			// Only drops of a whole cliff or more have a face
			if (dropA == 0 && dropB == 0)
				return false;

			var centre = map.CenterOfCell(cell);
			var baseZ = centre.Z - ramp.CenterHeightOffset;
			var a = ramp.Corners[cornerA];
			var b = ramp.Corners[cornerB];
			var topA = new WPos(centre.X + a.X, centre.Y + a.Y, baseZ + a.Z);
			var topB = new WPos(centre.X + b.X, centre.Y + b.Y, baseZ + b.Z);

			var q0 = worldRenderer.ScreenPosition(topA);
			var q1 = worldRenderer.ScreenPosition(topB);
			var q2 = worldRenderer.ScreenPosition(topB - new WVec(0, 0, dropB));
			var q3 = worldRenderer.ScreenPosition(topA - new WVec(0, 0, dropA));

			return Inside(p, q0, q1, q2, q3);
		}

		const int StepZ = 724;

		static bool Inside(float2 p, float2 a, float2 b, float2 c, float2 d)
		{
			var s1 = Cross(a, b, p);
			var s2 = Cross(b, c, p);
			var s3 = Cross(c, d, p);
			var s4 = Cross(d, a, p);
			var neg = s1 < 0 || s2 < 0 || s3 < 0 || s4 < 0;
			var pos = s1 > 0 || s2 > 0 || s3 > 0 || s4 > 0;
			return !(neg && pos);
		}

		static float Cross(float2 a, float2 b, float2 p)
		{
			return (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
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
