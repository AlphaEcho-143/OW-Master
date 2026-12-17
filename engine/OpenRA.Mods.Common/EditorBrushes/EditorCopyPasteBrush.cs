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
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.Common.Widgets
{
	[Flags]
	public enum MapCopyFilters
	{
		None = 0,
		Terrain = 1,
		Resources = 2,
		Actors = 4,
		All = Terrain | Resources | Actors
	}

	public sealed class EditorCopyPasteBrush : IEditorBrush
	{
		enum State { SelectFirst, SelectSecond, Paste }

		readonly WorldRenderer worldRenderer;
		readonly EditorViewportControllerWidget editorWidget;
		readonly EditorSelectionLayer selectionLayer;
		readonly EditorActorLayer editorLayer;
		readonly Func<MapCopyFilters> getCopyFilters;
		readonly EditorActionManager editorActionManager;

		State state;
		CPos start;
		CPos end;

		// Number of clockwise quarter turns applied to the pasted selection.
		int rotation;

		public EditorCopyPasteBrush(EditorViewportControllerWidget editorWidget, WorldRenderer wr, Func<MapCopyFilters> getCopyFilters)
		{
			this.editorWidget = editorWidget;
			worldRenderer = wr;

			editorActionManager = wr.World.WorldActor.Trait<EditorActionManager>();

			selectionLayer = wr.World.WorldActor.Trait<EditorSelectionLayer>();
			editorLayer = wr.World.WorldActor.Trait<EditorActorLayer>();
			this.getCopyFilters = getCopyFilters;
		}

		public bool HandleMouseInput(MouseInput mi)
		{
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

			if (mi.Button == MouseButton.Left && (mi.Event == MouseInputEvent.Up || mi.Event == MouseInputEvent.Down))
			{
				var cell = worldRenderer.Viewport.ViewToWorld(mi.Location);
				switch (state)
				{
					case State.SelectFirst:
						if (mi.Event != MouseInputEvent.Down)
							break;
						start = cell;
						selectionLayer.SetCopyRegion(start, end);
						state = State.SelectSecond;
						break;
					case State.SelectSecond:
						if (mi.Event != MouseInputEvent.Up)
							break;
						end = cell;
						selectionLayer.SetCopyRegion(start, end);
						state = State.Paste;
						break;
					case State.Paste:
					{
						if (mi.Event != MouseInputEvent.Down)
							break;
						var gridType = worldRenderer.World.Map.Grid.Type;
						var source = CellRegion.BoundingRegion(gridType, new[] { start, end });
						Copy(source, cell);
						break;
					}
				}

				return true;
			}

			return false;
		}

		/// <summary>Turns the pending paste by 90 degrees clockwise.</summary>
		public void Rotate()
		{
			if (state == State.Paste)
				rotation = (rotation + 1) & 3;
		}

		static CVec Turn(CVec v, int quarterTurns)
		{
			// One clockwise quarter turn in cell space: east (1,0) becomes south (0,1).
			for (var i = 0; i < (quarterTurns & 3); i++)
				v = new CVec(-v.Y, v.X);

			return v;
		}

		/// <summary>Maps a source cell to where it lands when the selection is pasted with its anchor (the second corner) at <paramref name="anchor"/>.</summary>
		CPos MapCell(CPos cell, CPos anchor)
		{
			return anchor + Turn(cell - end, rotation);
		}

		void Copy(CellRegion source, CPos anchor)
		{
			var map = worldRenderer.World.Map;
			var mapTiles = map.Tiles;
			var mapHeight = map.Height;
			var mapResources = map.Resources;

			var previews = new Dictionary<string, ActorReference>();
			var tiles = new Dictionary<CPos, (TerrainTile, ResourceTile, byte)>();
			var copyFilters = getCopyFilters();

			foreach (var cell in source)
			{
				var target = MapCell(cell, anchor);
				if (!mapTiles.Contains(cell) || !mapTiles.Contains(target))
					continue;

				tiles[target] = (mapTiles[cell], mapResources[cell], mapHeight[cell]);

				if (copyFilters.HasFlag(MapCopyFilters.Actors))
				{
					foreach (var preview in editorLayer.PreviewsAt(cell))
					{
						if (previews.ContainsKey(preview.ID))
							continue;

						previews.Add(preview.ID, MoveActor(preview, anchor));
					}
				}
			}

			var dest = new CellRegion(map.Grid.Type, MapCell(source.TopLeft, anchor), MapCell(source.BottomRight, anchor));
			if (rotation != 0 && tiles.Count > 0)
				dest = CellRegion.BoundingRegion(map.Grid.Type, tiles.Keys);

			var action = new CopyPasteEditorAction(copyFilters, map, tiles, previews, editorLayer, dest);
			editorActionManager.Add(action);
		}

		ActorReference MoveActor(EditorActorPreview preview, CPos anchor)
		{
			var copy = preview.Export();
			var locationInit = copy.GetOrDefault<LocationInit>();
			if (locationInit == null)
				return copy;

			var location = locationInit.Value;
			var newLocation = MapCell(location, anchor);

			if (rotation != 0)
			{
				// Rotate about the middle of the actor's footprint so that buildings stay on their own cells.
				var cells = preview.Footprint.Keys.ToList();
				if (cells.Count > 1)
				{
					var minX = cells.Min(c => c.X);
					var maxX = cells.Max(c => c.X);
					var minY = cells.Min(c => c.Y);
					var maxY = cells.Max(c => c.Y);

					// Work in half cells to keep the centre exact for even sizes.
					var cx2 = minX + maxX;
					var cy2 = minY + maxY;
					var rel2x = cx2 - 2 * end.X;
					var rel2y = cy2 - 2 * end.Y;
					for (var i = 0; i < rotation; i++)
					{
						var t = rel2x;
						rel2x = -rel2y;
						rel2y = t;
					}

					var newCx2 = 2 * anchor.X + rel2x;
					var newCy2 = 2 * anchor.Y + rel2y;
					var w = maxX - minX;
					var h = maxY - minY;

					// Keep the offset between the actor's origin and its footprint.
					var originDx = location.X - minX;
					var originDy = location.Y - minY;
					var newMinX = (newCx2 - w) / 2;
					var newMinY = (newCy2 - h) / 2;
					newLocation = new CPos(newMinX + originDx, newMinY + originDy);
				}

				var facing = copy.GetOrDefault<FacingInit>();
				if (facing != null)
				{
					copy.RemoveAll<FacingInit>();
					copy.Add(new FacingInit(facing.Value + new WAngle(256 * rotation)));
				}
			}

			copy.RemoveAll<LocationInit>();
			copy.Add(new LocationInit(newLocation));
			return copy;
		}

		public void Tick()
		{
			var cell = worldRenderer.Viewport.ViewToWorld(Viewport.LastMousePos);
			if (state == State.Paste)
			{
				var gridType = worldRenderer.World.Map.Grid.Type;
				var source = CellRegion.BoundingRegion(gridType, new[] { start, end });
				selectionLayer.SetPasteCells(source.Select(c => MapCell(c, cell)).ToList());
				return;
			}

			if (state == State.SelectFirst)
				start = end = cell;
			else if (state == State.SelectSecond)
				end = cell;

			selectionLayer.SetCopyRegion(start, end);
		}

		public void Dispose()
		{
			selectionLayer.Clear();
		}
	}

	sealed class CopyPasteEditorAction : IEditorAction
	{
		[TranslationReference("amount")]
		const string CopiedTiles = "notification-copied-tiles";

		public string Text { get; }

		readonly MapCopyFilters copyFilters;
		readonly Dictionary<CPos, (TerrainTile Tile, ResourceTile Resource, byte Height)> tiles;
		readonly Dictionary<string, ActorReference> previews;
		readonly EditorActorLayer editorLayer;
		readonly CellRegion dest;
		readonly CellLayer<TerrainTile> mapTiles;
		readonly CellLayer<byte> mapHeight;
		readonly CellLayer<ResourceTile> mapResources;

		readonly Queue<UndoCopyPaste> undoCopyPastes = new();
		readonly Queue<EditorActorPreview> removedActors = new();
		readonly Queue<EditorActorPreview> addedActorPreviews = new();

		public CopyPasteEditorAction(MapCopyFilters copyFilters, Map map,
			Dictionary<CPos, (TerrainTile Tile, ResourceTile Resource, byte Height)> tiles, Dictionary<string, ActorReference> previews,
			EditorActorLayer editorLayer, CellRegion dest)
		{
			this.copyFilters = copyFilters;
			this.tiles = tiles;
			this.previews = previews;
			this.editorLayer = editorLayer;
			this.dest = dest;

			mapTiles = map.Tiles;
			mapHeight = map.Height;
			mapResources = map.Resources;

			Text = TranslationProvider.GetString(CopiedTiles, Translation.Arguments("amount", tiles.Count));
		}

		public void Execute()
		{
			Do();
		}

		public void Do()
		{
			foreach (var kv in tiles)
			{
				undoCopyPastes.Enqueue(new UndoCopyPaste(kv.Key, mapTiles[kv.Key], mapResources[kv.Key], mapHeight[kv.Key]));

				if (copyFilters.HasFlag(MapCopyFilters.Terrain))
					mapTiles[kv.Key] = kv.Value.Tile;

				if (copyFilters.HasFlag(MapCopyFilters.Resources))
					mapResources[kv.Key] = kv.Value.Resource;

				mapHeight[kv.Key] = kv.Value.Height;
			}

			if (copyFilters.HasFlag(MapCopyFilters.Actors))
			{
				var removeActors = dest.SelectMany(editorLayer.PreviewsAt).Distinct().ToList();
				foreach (var preview in removeActors)
				{
					removedActors.Enqueue(preview);
					editorLayer.Remove(preview);
				}
			}

			foreach (var kv in previews)
				addedActorPreviews.Enqueue(editorLayer.Add(kv.Value));
		}

		public void Undo()
		{
			while (undoCopyPastes.Count > 0)
			{
				var undoCopyPaste = undoCopyPastes.Dequeue();

				var cell = undoCopyPaste.Cell;

				if (copyFilters.HasFlag(MapCopyFilters.Terrain))
					mapTiles[cell] = undoCopyPaste.MapTile;

				if (copyFilters.HasFlag(MapCopyFilters.Resources))
					mapResources[cell] = undoCopyPaste.ResourceTile;

				mapHeight[cell] = undoCopyPaste.Height;
			}

			while (addedActorPreviews.Count > 0)
				editorLayer.Remove(addedActorPreviews.Dequeue());

			if (copyFilters.HasFlag(MapCopyFilters.Actors))
				while (removedActors.Count > 0)
					editorLayer.Add(removedActors.Dequeue());
		}
	}

	sealed class UndoCopyPaste
	{
		public CPos Cell { get; }
		public TerrainTile MapTile { get; }
		public ResourceTile ResourceTile { get; }
		public byte Height { get; }

		public UndoCopyPaste(CPos cell, TerrainTile mapTile, ResourceTile resourceTile, byte height)
		{
			Cell = cell;
			MapTile = mapTile;
			ResourceTile = resourceTile;
			Height = height;
		}
	}
}
