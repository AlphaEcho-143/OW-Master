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
using System.IO;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.Common.Widgets
{
	public sealed class EditorTileBrush : IEditorBrush
	{
		public readonly ushort Template;

		readonly WorldRenderer worldRenderer;
		readonly World world;
		readonly ITemplatedTerrainInfo terrainInfo;
		readonly EditorViewportControllerWidget editorWidget;
		readonly EditorActionManager editorActionManager;
		readonly EditorCursorLayer editorCursor;
		readonly int cursorToken;

		readonly EditorSelectionLayer selectionLayer;

		// Which ramp a terrain painted over a ramp becomes, or null if the tileset has no ramp variants
		readonly System.Func<ushort, ushort, ushort?> repaint;

		// Everything painted between pressing and releasing the button is one undo step.
		PaintStrokeEditorAction stroke;
		bool painting;
		CPos? lastCell;

		public EditorTileBrush(EditorViewportControllerWidget editorWidget, ushort id, WorldRenderer wr)
		{
			this.editorWidget = editorWidget;
			worldRenderer = wr;
			world = wr.World;
			terrainInfo = world.Map.Rules.TerrainInfo as ITemplatedTerrainInfo;
			if (terrainInfo == null)
				throw new InvalidDataException("EditorTileBrush can only be used with template-based tilesets");

			editorActionManager = world.WorldActor.Trait<EditorActionManager>();
			editorCursor = world.WorldActor.Trait<EditorCursorLayer>();
			selectionLayer = world.WorldActor.TraitOrDefault<EditorSelectionLayer>();
			repaint = EditorElevation.RampRepainter(world);

			Template = id;
			worldRenderer = wr;
			world = wr.World;

			var template = terrainInfo.Templates.First(t => t.Value.Id == id).Value;
			cursorToken = editorCursor.SetTerrainTemplate(wr, template);
		}

		public bool HandleMouseInput(MouseInput mi)
		{
			if (mi.Event == MouseInputEvent.Scroll && mi.Modifiers.HasModifier(Modifiers.Alt))
			{
				EditorBrushOptions.ChangeSize(mi.Delta.Y > 0 ? 1 : -1);
				editorWidget.SetTooltip($"Brush size: {EditorBrushOptions.Size}");
				return true;
			}

			if ((mi.Event == MouseInputEvent.Move || mi.Event == MouseInputEvent.Down) && IsSingleCellTemplate()
				&& selectionLayer != null && editorCursor.CurrentToken == cursorToken)
				selectionLayer.BrushFootprint = EditorSymmetry.WithMirrors(world.Map, EditorBrushOptions.CellsAround(worldRenderer.Viewport.ViewToWorld(mi.Location)).ToList());

			// Exclusively uses left and right mouse buttons, but nothing else
			if (mi.Button != MouseButton.Left && mi.Button != MouseButton.Right)
				return false;

			if (mi.Button == MouseButton.Right)
			{
				if (mi.Event == MouseInputEvent.Up)
				{
					editorWidget.ClearBrush();
					return true;
				}

				return false;
			}

			if (mi.Button == MouseButton.Left)
			{
				if (mi.Event == MouseInputEvent.Down)
				{
					painting = true;
					lastCell = null;
					stroke = null;
				}
				else if (mi.Event == MouseInputEvent.Up)
				{
					painting = false;
					lastCell = null;
					stroke = null;
				}
			}

			if (!painting)
				return true;

			if (mi.Event != MouseInputEvent.Down && mi.Event != MouseInputEvent.Move)
				return true;

			if (editorCursor.CurrentToken != cursorToken)
				return false;

			var cell = worldRenderer.Viewport.ViewToWorld(mi.Location);
			var isMoving = mi.Event == MouseInputEvent.Move;

			if (mi.Modifiers.HasModifier(Modifiers.Shift))
			{
				FloodFillWithBrush(cell);
				foreach (var image in EditorSymmetry.Images(world.Map, cell))
					FloodFillWithBrush(image);

				painting = false;
			}
			else if (IsSingleCellTemplate())
				PaintBrush(cell, isMoving);
			else
				PaintCell(cell, isMoving);

			return true;
		}

		bool IsSingleCellTemplate()
		{
			var template = terrainInfo.Templates[Template];
			return template.Size.X == 1 && template.Size.Y == 1;
		}

		// Paints a BrushSize x BrushSize square at the cursor, and every cell crossed since the previous mouse
		// event so that fast drags leave no gaps. Everything painted by one event is a single undo step.
		void PaintBrush(CPos cell, bool isMoving)
		{
			var map = world.Map;
			var from = isMoving && lastCell.HasValue ? lastCell.Value : cell;
			lastCell = cell;

			var seen = new HashSet<CPos>();
			var cells = new List<CPos>();
			foreach (var c in EditorBrushOptions.CellsOnLine(from, cell))
			{
				foreach (var p in EditorBrushOptions.CellsAround(c))
				{
					if (!map.Tiles.Contains(p))
						continue;

					// While dragging, skip cells that already hold what this brush would put there
					if (isMoving && map.Tiles[p].Type == (repaint?.Invoke(map.Tiles[p].Type, Template) ?? Template))
						continue;

					if (seen.Add(p))
						cells.Add(p);
				}
			}

			if (cells.Count == 0)
				return;

			if (EditorSymmetry.Active)
				cells = EditorSymmetry.WithMirrors(map, cells);

			AddToStroke(cells.Count == 1
				? new PaintTileEditorAction(Template, map, cells[0], repaint)
				: new PaintTileAreaEditorAction(Template, map, cells, repaint), cells.Count);

			// Edge tiles are part of the same undo step as the stroke that caused them
			if (EditorBrushOptions.AutoEdges)
				foreach (var (c, t) in EditorAutoTiler.Fixups(world, cells))
					stroke.Extend(new PaintTileEditorAction(t, map, c), 0);
		}

		void AddToStroke(IEditorAction action, int tiles)
		{
			if (stroke == null)
			{
				stroke = new PaintStrokeEditorAction(action, tiles);
				editorActionManager.Add(stroke);
			}
			else
				stroke.Extend(action, tiles);
		}

		void PaintCell(CPos cell, bool isMoving)
		{
			var template = terrainInfo.Templates[Template];
			if (isMoving && PlacementOverlapsSameTemplate(template, cell))
				return;

			AddToStroke(new PaintTileEditorAction(Template, world.Map, cell), 1);

			// A template mirrors to the mirrored footprint; the artwork itself is not flipped
			if (EditorSymmetry.Active)
			{
				var far = cell + new CVec(template.Size.X - 1, template.Size.Y - 1);
				var placed = new HashSet<CPos> { cell };
				foreach (var (mx, my) in EditorSymmetry.Variants())
				{
					var a = EditorSymmetry.Mirror(world.Map, cell, mx, my);
					var b = EditorSymmetry.Mirror(world.Map, far, mx, my);
					var origin = new CPos(System.Math.Min(a.X, b.X), System.Math.Min(a.Y, b.Y));
					if (placed.Add(origin))
						AddToStroke(new PaintTileEditorAction(Template, world.Map, origin), 1);
				}
			}
		}

		void FloodFillWithBrush(CPos cell)
		{
			var map = world.Map;
			if (!map.Contains(cell))
				return;

			var mapTiles = map.Tiles;
			var replace = mapTiles[cell];

			// With auto edges on, a plain tile and its edge variants are the same terrain, so a fill flows across them
			var terrainOf = EditorAutoTiler.TerrainResolver(world, EditorBrushOptions.AutoEdges);
			if (terrainOf(replace.Type) == terrainOf(Template))
				return;

			System.Func<IEnumerable<CPos>, List<(CPos Cell, ushort Template)>> fixups = null;
			if (EditorBrushOptions.AutoEdges)
				fixups = painted => EditorAutoTiler.Fixups(world, painted);

			editorActionManager.Add(new FloodFillEditorAction(Template, map, cell, terrainOf, fixups, repaint));
		}

		bool PlacementOverlapsSameTemplate(TerrainTemplateInfo template, CPos cell)
		{
			var map = world.Map;
			var mapTiles = map.Tiles;
			var i = 0;
			for (var y = 0; y < template.Size.Y; y++)
			{
				for (var x = 0; x < template.Size.X; x++, i++)
				{
					if (template.Contains(i) && template[i] != null)
					{
						var c = cell + new CVec(x, y);
						if (mapTiles.Contains(c) && mapTiles[c].Type == template.Id)
							return true;
					}
				}
			}

			return false;
		}

		public void Tick() { }

		public void Dispose()
		{
			editorCursor.Clear(cursorToken);
			if (selectionLayer != null)
				selectionLayer.BrushFootprint = null;
		}
	}

	sealed class PaintTileEditorAction : IEditorAction
	{
		[TranslationReference("id")]
		const string AddedTile = "notification-added-tile";

		public string Text { get; }

		readonly ushort template;
		readonly Map map;
		readonly CPos cell;

		readonly Queue<UndoTile> undoTiles = new();
		readonly TerrainTemplateInfo terrainTemplate;
		readonly System.Func<ushort, ushort, ushort?> repaint;

		public PaintTileEditorAction(ushort template, Map map, CPos cell, System.Func<ushort, ushort, ushort?> repaint = null)
		{
			this.template = template;
			this.map = map;
			this.cell = cell;
			this.repaint = repaint;

			var terrainInfo = (ITemplatedTerrainInfo)map.Rules.TerrainInfo;
			terrainTemplate = terrainInfo.Templates[template];
			Text = TranslationProvider.GetString(AddedTile, Translation.Arguments("id", terrainTemplate.Id));
		}

		public void Execute()
		{
			Do();
		}

		public void Do()
		{
			var mapTiles = map.Tiles;
			var mapHeight = map.Height;
			var baseHeight = mapHeight.Contains(cell) ? mapHeight[cell] : (byte)0;

			var i = 0;
			for (var y = 0; y < terrainTemplate.Size.Y; y++)
			{
				for (var x = 0; x < terrainTemplate.Size.X; x++, i++)
				{
					if (terrainTemplate.Contains(i) && terrainTemplate[i] != null)
					{
						var index = terrainTemplate.PickAny ? (byte)Game.CosmeticRandom.Next(0, terrainTemplate.TilesCount) : (byte)i;
						var c = cell + new CVec(x, y);
						if (!mapTiles.Contains(c))
							continue;

						undoTiles.Enqueue(new UndoTile(c, mapTiles[c], mapHeight[c]));

						// Painting a terrain over a ramp keeps the ramp, in the colour of that terrain
						var placed = template;
						if (repaint != null && terrainTemplate.Size.X == 1 && terrainTemplate.Size.Y == 1)
							placed = repaint(mapTiles[c].Type, template) ?? template;

						// The tile index belongs to the painted template: a swapped-in ramp has its own single picture
						mapTiles[c] = new TerrainTile(placed, placed == template ? index : (byte)0);
						mapHeight[c] = (byte)(baseHeight + terrainTemplate[index].Height).Clamp(0, map.Grid.MaximumTerrainHeight);
					}
				}
			}
		}

		public void Undo()
		{
			var mapTiles = map.Tiles;
			var mapHeight = map.Height;

			while (undoTiles.Count > 0)
			{
				var undoTile = undoTiles.Dequeue();

				mapTiles[undoTile.Cell] = undoTile.MapTile;
				mapHeight[undoTile.Cell] = undoTile.Height;
			}
		}
	}

	sealed class PaintStrokeEditorAction : IEditorAction
	{
		readonly List<IEditorAction> actions = new();
		int tiles;

		public string Text => $"Painted {tiles} tiles";

		public PaintStrokeEditorAction(IEditorAction first, int count)
		{
			actions.Add(first);
			tiles = count;
		}

		public void Execute()
		{
			Do();
		}

		// Called as the stroke continues; the new part is applied immediately.
		public void Extend(IEditorAction action, int count)
		{
			action.Execute();
			actions.Add(action);
			tiles += count;
		}

		public void Do()
		{
			foreach (var a in actions)
				a.Do();
		}

		public void Undo()
		{
			for (var i = actions.Count - 1; i >= 0; i--)
				actions[i].Undo();
		}
	}

	sealed class PaintTileAreaEditorAction : IEditorAction
	{
		public string Text { get; }

		readonly List<PaintTileEditorAction> actions = new();

		public PaintTileAreaEditorAction(ushort template, Map map, List<CPos> cells, System.Func<ushort, ushort, ushort?> repaint = null)
		{
			foreach (var c in cells)
				actions.Add(new PaintTileEditorAction(template, map, c, repaint));

			Text = $"Painted {cells.Count} tiles (template {template})";
		}

		public void Execute()
		{
			Do();
		}

		public void Do()
		{
			foreach (var a in actions)
				a.Do();
		}

		public void Undo()
		{
			for (var i = actions.Count - 1; i >= 0; i--)
				actions[i].Undo();
		}
	}

	sealed class FloodFillEditorAction : IEditorAction
	{
		[TranslationReference("id")]
		const string FilledTile = "notification-filled-tile";

		public string Text { get; }

		readonly ushort template;
		readonly Map map;
		readonly CPos cell;
		readonly System.Func<ushort, ushort> terrainOf;
		readonly System.Func<IEnumerable<CPos>, List<(CPos Cell, ushort Template)>> fixups;
		readonly System.Func<ushort, ushort, ushort?> repaint;

		// A stack, because a cell can be recorded twice (filled, then given an edge tile) and must be restored in reverse
		readonly Stack<UndoTile> undoTiles = new();
		readonly List<CPos> painted = new();
		readonly TerrainTemplateInfo terrainTemplate;

		public FloodFillEditorAction(ushort template, Map map, CPos cell, System.Func<ushort, ushort> terrainOf,
			System.Func<IEnumerable<CPos>, List<(CPos Cell, ushort Template)>> fixups, System.Func<ushort, ushort, ushort?> repaint = null)
		{
			this.template = template;
			this.map = map;
			this.cell = cell;
			this.terrainOf = terrainOf;
			this.fixups = fixups;
			this.repaint = repaint;

			var terrainInfo = (ITemplatedTerrainInfo)map.Rules.TerrainInfo;
			terrainTemplate = terrainInfo.Templates[template];
			Text = TranslationProvider.GetString(FilledTile, Translation.Arguments("id", terrainTemplate.Id));
		}

		public void Execute()
		{
			Do();
		}

		public void Do()
		{
			var queue = new Queue<CPos>();
			var touched = new CellLayer<bool>(map);
			var mapTiles = map.Tiles;
			var replace = mapTiles[cell];
			var replaceTerrain = terrainOf(replace.Type);
			painted.Clear();

			void MaybeEnqueue(CPos newCell)
			{
				if (map.Contains(cell) && !touched[newCell])
				{
					queue.Enqueue(newCell);
					touched[newCell] = true;
				}
			}

			bool ShouldPaint(CPos cellToCheck)
			{
				for (var y = 0; y < terrainTemplate.Size.Y; y++)
				{
					for (var x = 0; x < terrainTemplate.Size.X; x++)
					{
						var c = cellToCheck + new CVec(x, y);
						if (!map.Contains(c) || terrainOf(mapTiles[c].Type) != replaceTerrain)
							return false;
					}
				}

				return true;
			}

			CPos FindEdge(CPos refCell, CVec direction)
			{
				while (true)
				{
					var newCell = refCell + direction;
					if (!ShouldPaint(newCell))
						return refCell;
					refCell = newCell;
				}
			}

			queue.Enqueue(cell);
			while (queue.Count > 0)
			{
				var queuedCell = queue.Dequeue();
				if (!ShouldPaint(queuedCell))
					continue;

				var previousCell = FindEdge(queuedCell, new CVec(-1 * terrainTemplate.Size.X, 0));
				var nextCell = FindEdge(queuedCell, new CVec(1 * terrainTemplate.Size.X, 0));

				for (var x = previousCell.X; x <= nextCell.X; x += terrainTemplate.Size.X)
				{
					PaintSingleCell(new CPos(x, queuedCell.Y));
					var upperCell = new CPos(x, queuedCell.Y - 1 * terrainTemplate.Size.Y);
					var lowerCell = new CPos(x, queuedCell.Y + 1 * terrainTemplate.Size.Y);

					if (ShouldPaint(upperCell))
						MaybeEnqueue(upperCell);
					if (ShouldPaint(lowerCell))
						MaybeEnqueue(lowerCell);
				}
			}

			if (fixups == null)
				return;

			foreach (var (c, t) in fixups(painted))
				SetEdgeTile(c, t);
		}

		public void Undo()
		{
			var mapTiles = map.Tiles;
			var mapHeight = map.Height;

			while (undoTiles.Count > 0)
			{
				var undoTile = undoTiles.Pop();

				mapTiles[undoTile.Cell] = undoTile.MapTile;
				mapHeight[undoTile.Cell] = undoTile.Height;
			}
		}

		void SetEdgeTile(CPos c, ushort edgeTemplate)
		{
			var mapTiles = map.Tiles;
			var mapHeight = map.Height;
			if (!mapTiles.Contains(c))
				return;

			var edge = ((ITemplatedTerrainInfo)map.Rules.TerrainInfo).Templates[edgeTemplate];
			undoTiles.Push(new UndoTile(c, mapTiles[c], mapHeight[c]));
			mapTiles[c] = new TerrainTile(edgeTemplate, EditorElevation.VariantIndex(map, edgeTemplate, c));
			mapHeight[c] = (byte)(mapHeight[c] + edge[0].Height).Clamp(0, map.Grid.MaximumTerrainHeight);
		}

		void PaintSingleCell(CPos cellToPaint)
		{
			var mapTiles = map.Tiles;
			var mapHeight = map.Height;
			var baseHeight = mapHeight.Contains(cellToPaint) ? mapHeight[cellToPaint] : (byte)0;

			var i = 0;
			for (var y = 0; y < terrainTemplate.Size.Y; y++)
			{
				for (var x = 0; x < terrainTemplate.Size.X; x++, i++)
				{
					if (terrainTemplate.Contains(i) && terrainTemplate[i] != null)
					{
						var index = terrainTemplate.PickAny ? (byte)Game.CosmeticRandom.Next(0, terrainTemplate.TilesCount) : (byte)i;
						var c = cellToPaint + new CVec(x, y);
						if (!mapTiles.Contains(c))
							continue;

						undoTiles.Push(new UndoTile(c, mapTiles[c], mapHeight[c]));
						painted.Add(c);

						// A ramp keeps its shape and takes the colour of the terrain being filled in
						var placed = template;
						if (repaint != null && terrainTemplate.Size.X == 1 && terrainTemplate.Size.Y == 1)
							placed = repaint(mapTiles[c].Type, template) ?? template;

						// The tile index belongs to the painted template: a swapped-in ramp has its own single picture
						mapTiles[c] = new TerrainTile(placed, placed == template ? index : (byte)0);
						mapHeight[c] = (byte)(baseHeight + terrainTemplate[index].Height).Clamp(0, map.Grid.MaximumTerrainHeight);
					}
				}
			}
		}
	}

	sealed class UndoTile
	{
		public CPos Cell { get; }
		public TerrainTile MapTile { get; }
		public byte Height { get; }

		public UndoTile(CPos cell, TerrainTile mapTile, byte height)
		{
			Cell = cell;
			MapTile = mapTile;
			Height = height;
		}
	}
}
