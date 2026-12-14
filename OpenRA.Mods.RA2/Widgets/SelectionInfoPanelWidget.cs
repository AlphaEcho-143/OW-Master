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
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	[Desc("Info panel for the current selection: cameo, name, health, morale, ammo and ability buttons for the focused unit type. " +
		"With several unit types selected, the cycle key switches the focused type.")]
	public class SelectionInfoPanelWidget : Widget
	{
		const int Slots = 6;
		const int MaxTabs = 10;
		const int TabStripHeight = 30;
		const int CargoColumns = 5;
		const int CargoRows = 2;
		const int MainHeight = 144;
		const int CargoHeight = 132;
		const int BoxGap = 4;

		[Desc("Panel chrome collection used for the background.")]
		public readonly string PanelCollection = "dialog";

		[Desc("Button chrome collection used for ability buttons and unit type tabs.")]
		public readonly string ButtonCollection = "button";

		[Desc("Hotkey that cycles the focused unit type.")]
		public readonly HotkeyReference CycleKey = new();

		[Desc("Ability slot N uses the hotkey named prefix + N.")]
		public readonly string AbilityKeyPrefix = "PanelAbility";

		public readonly string TitleFont = "Bold";
		public readonly string TextFont = "Regular";

		sealed class Group
		{
			public string Key;
			public string Name;
			public Player Owner;
			public readonly List<Actor> Actors = new();
		}

		sealed class AmmoStat
		{
			public string Name;
			public int Current;
			public int Max;
		}

		readonly World world;
		readonly WorldRenderer worldRenderer;
		readonly List<Group> groups = new();
		readonly List<AmmoStat> ammo = new();
		readonly PanelAbility[] abilities = new PanelAbility[Slots];
		readonly bool[] abilityEnabled = new bool[Slots];
		readonly bool[] abilityActive = new bool[Slots];
		readonly List<(Actor Transport, Actor Passenger)> cargoSlots = new();
		readonly HotkeyReference[] abilityKeys = new HotkeyReference[Slots];
		readonly Dictionary<string, (Sprite Sprite, string Palette)> cameoCache = new();

		int focus;
		string focusKey;
		int hp, maxHp;
		string armorType;
		int morale, maxMorale, moraleUnits, shakenUnits, panickedUnits;
		bool canCommand;
		bool hasCargo;
		bool cargoCanUnload;
		int cargoWeight, cargoMaxWeight;

		[ObjectCreator.UseCtor]
		public SelectionInfoPanelWidget(World world, WorldRenderer worldRenderer)
		{
			this.world = world;
			this.worldRenderer = worldRenderer;
		}

		// Layout. Everything is relative to the widget bounds.
		static Rectangle CameoRect(Rectangle rb) => new Rectangle(rb.X + 10, rb.Y + 26, 64, 48);

		static Rectangle AbilityRect(Rectangle rb, int slot) => new Rectangle(rb.X + 10 + slot * 62, rb.Y + 84, 58, 36);

		// The panel is two boxes stacked in the widget bounds: the main box on top, the cargo box under it.
		// The cargo box is only drawn for units that can carry passengers. Without it, the main box drops to the
		// bottom of the widget, which is where it sat before the cargo box existed.
		Rectangle MainBounds
		{
			get
			{
				var r = RenderBounds;
				var drop = CargoBoxVisible ? 0 : CargoHeight + BoxGap;
				return new Rectangle(r.X, r.Y + drop, r.Width, MainHeight);
			}
		}

		Rectangle CargoBounds
		{
			get
			{
				var r = RenderBounds;
				return new Rectangle(r.X, r.Y + MainHeight + BoxGap, r.Width, CargoHeight);
			}
		}

		bool CargoBoxVisible => groups.Count > 0 && hasCargo;

		public override Rectangle EventBounds
		{
			get
			{
				if (groups.Count == 0)
					return Rectangle.Empty;

				// The unit type tabs sit in a strip above the main box.
				var main = MainBounds;
				var top = groups.Count > 1 ? TabStripHeight : 0;
				var height = top + MainHeight + (CargoBoxVisible ? BoxGap + CargoHeight : 0);
				return new Rectangle(main.X, main.Y - top, main.Width, height);
			}
		}

		// Passenger tiles, left to right and top to bottom. Empty seats get a dim tile.
		static Rectangle CargoRect(Rectangle cb, int index)
		{
			return new Rectangle(cb.X + 10 + (index % CargoColumns) * 54, cb.Y + 26 + (index / CargoColumns) * 44, 50, 40);
		}

		static Rectangle UnloadAllRect(Rectangle cb) => new Rectangle(cb.Right - 10 - 90, cb.Y + 26, 90, 30);

		int CargoCapacity => CargoColumns * CargoRows;

		// With more passengers than tiles, the last tile becomes a "+N" marker.
		int CargoShown => cargoSlots.Count > CargoCapacity ? CargoCapacity - 1 : cargoSlots.Count;

		int TabStart(int count) => Math.Max(0, Math.Min(focus - MaxTabs / 2, count - MaxTabs));

		int TabCount(int count) => Math.Min(count, MaxTabs);

		Rectangle TabRect(Rectangle rb, int index, int count)
		{
			var position = index - TabStart(count);
			return new Rectangle(rb.X + position * 38, rb.Y - TabStripHeight, 36, 26);
		}

		int TabAt(int2 p)
		{
			if (groups.Count < 2)
				return -1;

			var rb = MainBounds;
			var start = TabStart(groups.Count);
			for (var i = start; i < start + TabCount(groups.Count); i++)
				if (TabRect(rb, i, groups.Count).Contains(p.X, p.Y))
					return i;

			return -1;
		}

		int CargoAt(int2 p)
		{
			if (!CargoBoxVisible)
				return -1;

			var cb = CargoBounds;
			for (var i = 0; i < CargoShown; i++)
				if (CargoRect(cb, i).Contains(p.X, p.Y))
					return i;

			return -1;
		}

		int AbilityAt(int2 p)
		{
			var rb = MainBounds;
			for (var slot = 0; slot < Slots; slot++)
				if (abilities[slot] != null && AbilityRect(rb, slot).Contains(p.X, p.Y))
					return slot;

			return -1;
		}

		HotkeyReference AbilityKey(int slot)
		{
			return abilityKeys[slot] ??= Game.ModData.Hotkeys[AbilityKeyPrefix + (slot + 1)];
		}

		static string DisplayName(Actor a)
		{
			var tooltip = a.Info.TraitInfos<TooltipInfo>().FirstOrDefault();
			return tooltip != null && !string.IsNullOrEmpty(tooltip.Name) ? tooltip.Name : a.Info.Name;
		}

		public override void Tick()
		{
			groups.Clear();
			var byKey = new Dictionary<string, Group>();
			foreach (var a in world.Selection.Actors)
			{
				if (a.IsDead || !a.IsInWorld)
					continue;

				if (!byKey.TryGetValue(a.Info.Name, out var g))
				{
					g = new Group { Key = a.Info.Name, Name = DisplayName(a), Owner = a.Owner };
					byKey.Add(g.Key, g);
					groups.Add(g);
				}

				g.Actors.Add(a);
			}

			// Alphabetical, so the order the cycle key walks through is the same every time.
			groups.Sort((x, y) =>
			{
				var c = string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
				return c != 0 ? c : string.CompareOrdinal(x.Key, y.Key);
			});

			focus = groups.FindIndex(g => g.Key == focusKey);
			if (focus < 0)
			{
				focus = 0;
				focusKey = groups.Count > 0 ? groups[0].Key : null;
			}

			if (groups.Count > 0)
				GatherStats(groups[focus]);
		}

		void GatherStats(Group g)
		{
			hp = maxHp = 0;
			morale = maxMorale = moraleUnits = shakenUnits = panickedUnits = 0;
			ammo.Clear();
			Array.Clear(abilities, 0, Slots);
			Array.Clear(abilityEnabled, 0, Slots);
			Array.Clear(abilityActive, 0, Slots);
			cargoSlots.Clear();
			hasCargo = false;
			cargoCanUnload = false;
			cargoWeight = cargoMaxWeight = 0;

			canCommand = world.LocalPlayer != null && g.Owner == world.LocalPlayer;

			// Units of one type share an armor class, so the first one speaks for the group.
			var armor = g.Actors[0].TraitsImplementing<Armor>().FirstOrDefault(t => !t.IsTraitDisabled);
			armorType = armor != null && !string.IsNullOrEmpty(armor.Info.Type) ? armor.Info.Type : "None";

			foreach (var a in g.Actors)
			{
				var health = a.TraitOrDefault<IHealth>();
				if (health != null)
				{
					hp += health.HP;
					maxHp += health.MaxHP;
				}

				var m = a.TraitOrDefault<Morale>();
				if (m != null && !m.IsTraitDisabled)
				{
					morale += m.CurrentMorale;
					maxMorale += m.Info.MaxMorale;
					moraleUnits++;
					if (m.IsShaken)
						shakenUnits++;
					if (m.IsPanicked)
						panickedUnits++;
				}

				// Pools line up by position, not by name, so pools that share a name stay separate.
				var poolIndex = 0;
				foreach (var pool in a.TraitsImplementing<AmmoPool>())
				{
					while (ammo.Count <= poolIndex)
						ammo.Add(new AmmoStat { Name = pool.Info.Name });

					var stat = ammo[poolIndex++];
					stat.Current += pool.CurrentAmmoCount;
					stat.Max += pool.Info.Ammo;
				}

				// Abilities are only offered for your own units.
				if (!canCommand)
					continue;

				var cargo = a.TraitOrDefault<Cargo>();
				if (cargo != null)
				{
					hasCargo = true;
					cargoMaxWeight += cargo.Info.MaxWeight;
					foreach (var passenger in cargo.Passengers)
					{
						cargoSlots.Add((a, passenger));
						var weight = passenger.Info.TraitInfoOrDefault<PassengerInfo>();
						cargoWeight += weight != null ? weight.Weight : 1;
					}

					if (!cargo.IsEmpty() && cargo.CanUnload())
						cargoCanUnload = true;
				}

				foreach (var ability in a.TraitsImplementing<PanelAbility>())
				{
					var slot = ability.Info.Slot - 1;
					if (slot < 0 || slot >= Slots)
						continue;

					abilities[slot] ??= ability;
					if (!ability.IsTraitDisabled)
					{
						abilityEnabled[slot] = true;
						if (ability.IsActive)
							abilityActive[slot] = true;
					}
				}
			}
		}

		void PlayClick(bool disabled = false)
		{
			var sound = ChromeMetrics.Get<string>(disabled ? "ClickDisabledSound" : "ClickSound");
			Game.Sound.PlayNotification(world.Map.Rules, null, "Sounds", sound, null);
		}

		void SetFocus(int index)
		{
			if (index < 0 || index >= groups.Count)
				return;

			focus = index;
			focusKey = groups[index].Key;
			GatherStats(groups[focus]);
		}

		void UnloadPassenger(int index)
		{
			if (!canCommand || index < 0 || index >= cargoSlots.Count)
				return;

			var (transport, passenger) = cargoSlots[index];
			var cargo = transport.TraitOrDefault<Cargo>();
			if (cargo == null || transport.IsDead || !cargo.CanUnload())
			{
				PlayClick(true);
				return;
			}

			world.IssueOrder(new Order("UnloadPassenger", transport, false) { ExtraData = passenger.ActorID });
			PlayClick();
		}

		void UnloadAll()
		{
			if (!canCommand || !cargoCanUnload)
			{
				PlayClick(true);
				return;
			}

			foreach (var a in groups[focus].Actors)
			{
				var cargo = a.TraitOrDefault<Cargo>();
				if (cargo != null && !a.IsDead && !cargo.IsEmpty() && cargo.CanUnload())
					world.IssueOrder(new Order("Unload", a, false));
			}

			PlayClick();
		}

		void Activate(int slot)
		{
			if (groups.Count == 0 || !canCommand || abilities[slot] == null)
				return;

			if (!abilityEnabled[slot] || string.IsNullOrEmpty(abilities[slot].Info.Order))
			{
				PlayClick(true);
				return;
			}

			foreach (var a in groups[focus].Actors)
			{
				if (a.IsDead || !a.IsInWorld)
					continue;

				foreach (var ability in a.TraitsImplementing<PanelAbility>())
					if (ability.Info.Slot == slot + 1 && !ability.IsTraitDisabled && !string.IsNullOrEmpty(ability.Info.Order))
						world.IssueOrder(new Order(ability.Info.Order, a, false));
			}

			PlayClick();
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (groups.Count == 0 || !EventBoundsContains(mi.Location))
				return false;

			// The strip above the main box is only ours where a tab is.
			if (!MainBounds.Contains(mi.Location) && !(CargoBoxVisible && CargoBounds.Contains(mi.Location)) && TabAt(mi.Location) < 0)
				return false;

			if (mi.Event == MouseInputEvent.Down && mi.Button == MouseButton.Left)
			{
				var tab = TabAt(mi.Location);
				if (tab >= 0)
				{
					SetFocus(tab);
					PlayClick();
					return true;
				}

				if (CargoBoxVisible && UnloadAllRect(CargoBounds).Contains(mi.Location))
				{
					UnloadAll();
					return true;
				}

				var passengerIndex = CargoAt(mi.Location);
				if (passengerIndex >= 0)
				{
					UnloadPassenger(passengerIndex);
					return true;
				}

				var slot = AbilityAt(mi.Location);
				if (slot >= 0)
					Activate(slot);
			}

			// Anything else over the panel stays with the panel, so clicks don't fall through to the map.
			return true;
		}

		public override bool HandleKeyPress(KeyInput e)
		{
			if (groups.Count == 0 || e.Event != KeyInputEvent.Down)
				return false;

			if (CycleKey.IsActivatedBy(e))
			{
				if (groups.Count < 2)
					return false;

				if (!e.IsRepeat)
				{
					SetFocus((focus + 1) % groups.Count);
					PlayClick();
				}

				return true;
			}

			for (var slot = 0; slot < Slots; slot++)
			{
				if (abilities[slot] == null || !AbilityKey(slot).IsActivatedBy(e))
					continue;

				if (!e.IsRepeat)
					Activate(slot);

				return true;
			}

			return false;
		}

		bool TryGetCameo(Actor actor, out Sprite sprite, out PaletteReference palette)
		{
			return TryGetCameo(actor.Info, actor.Owner, out sprite, out palette);
		}

		bool TryGetCameo(ActorInfo info, Player owner, out Sprite sprite, out PaletteReference palette)
		{
			sprite = null;
			palette = null;

			var key = info.Name + "|" + owner.InternalName;
			if (!cameoCache.TryGetValue(key, out var cached))
			{
				cached = (null, null);
				var rsi = info.TraitInfoOrDefault<RenderSpritesInfo>();
				var bi = info.TraitInfoOrDefault<BuildableInfo>();
				if (rsi != null && bi != null && !string.IsNullOrEmpty(bi.Icon))
				{
					var image = rsi.GetImage(info, owner.Faction.InternalName);
					var icon = new Animation(world, image);
					if (icon.HasSequence(bi.Icon))
					{
						icon.Play(bi.Icon);
						cached = (icon.Image, bi.IconPaletteIsPlayerPalette ? bi.IconPalette + owner.InternalName : bi.IconPalette);
					}
				}

				cameoCache[key] = cached;
			}

			if (cached.Sprite == null)
				return false;

			sprite = cached.Sprite;
			palette = worldRenderer.Palette(cached.Palette);
			return true;
		}

		static string PoolLabel(string name)
		{
			return string.IsNullOrEmpty(name) ? "" : char.ToUpperInvariant(name[0]) + name.Substring(1);
		}

		static string Fit(string text, int width, SpriteFont font)
		{
			return WidgetUtils.TruncateText(text, Math.Max(width, 0), font);
		}

		static void DrawBar(Rectangle r, float fraction, Color fill)
		{
			WidgetUtils.FillRectWithColor(new Rectangle(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Color.Black);
			WidgetUtils.FillRectWithColor(r, Color.FromArgb(255, 40, 40, 40));
			var w = (int)(r.Width * Math.Max(0f, Math.Min(1f, fraction)));
			if (w > 0)
				WidgetUtils.FillRectWithColor(new Rectangle(r.X, r.Y, w, r.Height), fill);
		}

		static void DrawText(SpriteFont font, string text, int x, int y, Color color)
		{
			font.DrawTextWithShadow(text, new float2(x, y), color, Color.Black, 1);
		}

		public override void Draw()
		{
			if (groups.Count == 0)
				return;

			var g = groups[focus];
			var rb = MainBounds;
			var title = Game.Renderer.Fonts[TitleFont];
			var text = Game.Renderer.Fonts[TextFont];
			var mouse = Viewport.LastMousePos;
			var hovering = Ui.MouseOverWidget == this;

			WidgetUtils.DrawPanel(PanelCollection, rb);

			// Cameo.
			var cameo = CameoRect(rb);
			WidgetUtils.FillRectWithColor(new Rectangle(cameo.X - 1, cameo.Y - 1, cameo.Width + 2, cameo.Height + 2), Color.Black);
			WidgetUtils.FillRectWithColor(cameo, Color.FromArgb(255, 24, 24, 24));
			if (TryGetCameo(g.Actors[0], out var sprite, out var palette))
				WidgetUtils.DrawSpriteCentered(sprite, palette, new float2(cameo.X + cameo.Width / 2f, cameo.Y + cameo.Height / 2f));

			// Armor class, in the free space to the right of the bars.
			var armorWidth = 96;
			var armorX = rb.Right - 10 - armorWidth;
			DrawText(text, "Armor", armorX, cameo.Y - 3, Color.FromArgb(255, 170, 170, 170));
			DrawText(title, Fit(armorType ?? "None", armorWidth, title), armorX, cameo.Y + 12, Color.White);

			var infoRight = armorX - 8;

			// Unit type tabs, only when more than one type is selected. They sit above the box so they never cover it.
			var nameRight = rb.Right - 10;
			if (groups.Count > 1)
			{
				var start = TabStart(groups.Count);
				for (var i = start; i < start + TabCount(groups.Count); i++)
				{
					var r = TabRect(rb, i, groups.Count);
					ButtonWidget.DrawBackground(ButtonCollection, r, false, false, hovering && r.Contains(mouse.X, mouse.Y), i == focus);

					var tab = groups[i];
					if (TryGetCameo(tab.Actors[0], out var tabSprite, out var tabPalette))
					{
						var scale = Math.Min(30f / tabSprite.Size.X, 18f / tabSprite.Size.Y);
						WidgetUtils.DrawSpriteCentered(tabSprite, tabPalette, new float2(r.X + r.Width / 2f, r.Y + 11), scale);
					}

					var count = tab.Actors.Count.ToString();
					DrawText(text, count, r.Right - 4 - text.Measure(count).X, r.Bottom - 17, Color.White);
				}
			}

			// Name, on its own line above the cameo.
			var name = g.Name + (g.Actors.Count > 1 ? " x" + g.Actors.Count : "");
			DrawText(title, Fit(name, nameRight - (rb.X + 10), title), rb.X + 10, rb.Y + 6, Color.White);

			// Bars sit right next to the cameo. Their rows are spread so the first bar is flush with the cameo's
			// top edge and the last one with its bottom edge.
			var barX = cameo.Right + 6;
			var barWidth = 112;
			var barHeight = 8;
			var hasMorale = moraleUnits > 0 && maxMorale > 0;
			var ammoRows = Math.Min(ammo.Count, 3);
			var rowCount = (maxHp > 0 ? 1 : 0) + (hasMorale ? 1 : 0) + ammoRows;
			var row = 0;

			int NextRowY()
			{
				var y = rowCount <= 1 ? cameo.Y : cameo.Y + row * (cameo.Height - barHeight) / (rowCount - 1);
				row++;
				return y;
			}

			if (maxHp > 0)
			{
				var y = NextRowY();
				var fraction = (float)hp / maxHp;
				var color = fraction >= 0.5f ? Color.FromArgb(255, 60, 200, 60) : fraction >= 0.25f ? Color.FromArgb(255, 230, 200, 40) : Color.FromArgb(255, 210, 50, 50);
				DrawBar(new Rectangle(barX, y, barWidth, barHeight), fraction, color);

				var textX = barX + barWidth + 8;
				DrawText(text, Fit(hp + "/" + maxHp, infoRight - textX, text), textX, y - 6, Color.White);
			}

			if (hasMorale)
			{
				var y = NextRowY();
				var fraction = (float)morale / maxMorale;
				var panicked = panickedUnits > 0;
				var shaken = shakenUnits > 0;
				var fill = panicked ? Color.FromArgb(255, 210, 50, 50) : shaken ? Color.FromArgb(255, 235, 140, 40) : Color.FromArgb(255, 70, 140, 255);
				var label = panicked ? Color.FromArgb(255, 255, 110, 110) : shaken ? Color.FromArgb(255, 255, 190, 100) : Color.White;
				DrawBar(new Rectangle(barX, y, barWidth, barHeight), fraction, fill);

				var textX = barX + barWidth + 8;
				DrawText(text, Fit("Morale " + (morale / moraleUnits), infoRight - textX, text), textX, y - 6, label);
			}

			// One bar per ammo pool.
			for (var i = 0; i < ammoRows; i++)
			{
				var stat = ammo[i];
				var y = NextRowY();
				var fraction = stat.Max > 0 ? (float)stat.Current / stat.Max : 0f;
				DrawBar(new Rectangle(barX, y, barWidth, barHeight), fraction, Color.FromArgb(255, 215, 170, 60));

				var textX = barX + barWidth + 8;
				var label = ammo.Count > 1 ? PoolLabel(stat.Name) + " " : "";
				DrawText(text, Fit(label + stat.Current + "/" + stat.Max, infoRight - textX, text), textX, y - 6, stat.Current == 0 ? Color.FromArgb(255, 255, 110, 110) : Color.White);
			}

			// Ability buttons.
			var hoverSlot = -1;
			for (var slot = 0; slot < Slots; slot++)
			{
				var ability = abilities[slot];
				if (ability == null)
					continue;

				var r = AbilityRect(rb, slot);
				var hover = hovering && r.Contains(mouse.X, mouse.Y);
				if (hover)
					hoverSlot = slot;

				var enabled = abilityEnabled[slot];
				ButtonWidget.DrawBackground(ButtonCollection, r, !enabled, false, hover, abilityActive[slot]);

				var label = string.IsNullOrEmpty(ability.Info.Label) ? ability.Info.Name : ability.Info.Label;
				var fg = enabled ? Color.White : Color.Gray;
				var labelText = Fit(label, r.Width - 6, title);

				// With an icon, the label and hotkey are drawn over it instead of beside it.
				var hasIcon = false;
				if (!string.IsNullOrEmpty(ability.Info.IconActor)
					&& world.Map.Rules.Actors.TryGetValue(ability.Info.IconActor.ToLowerInvariant(), out var iconInfo)
					&& TryGetCameo(iconInfo, g.Owner, out var iconSprite, out var iconPalette))
				{
					var scale = Math.Min((r.Width - 6) / iconSprite.Size.X, (r.Height - 6) / iconSprite.Size.Y);
					WidgetUtils.DrawSpriteCentered(iconSprite, iconPalette, new float2(r.X + r.Width / 2f, r.Y + r.Height / 2f), scale);
					if (!enabled)
						WidgetUtils.FillRectWithColor(new Rectangle(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4), Color.FromArgb(150, 0, 0, 0));

					hasIcon = true;
				}

				DrawText(title, labelText, r.X + (r.Width - title.Measure(labelText).X) / 2, hasIcon ? r.Bottom - 17 : r.Y + 2, fg);

				var hotkey = AbilityKey(slot).GetValue();
				if (hotkey.IsValid())
				{
					var keyText = Fit(hotkey.DisplayString(), r.Width - 6, text);
					var keyX = hasIcon ? r.X + 4 : r.X + (r.Width - text.Measure(keyText).X) / 2;
					DrawText(text, keyText, keyX, hasIcon ? r.Y - 1 : r.Y + 18, enabled ? Color.FromArgb(255, 200, 200, 200) : Color.DimGray);
				}
			}

			// Hint line.
			var hint = "";
			if (hoverSlot >= 0)
			{
				var info = abilities[hoverSlot].Info;
				hint = info.Name + (string.IsNullOrEmpty(info.Description) ? "" : ": " + info.Description);
			}
			else if (groups.Count > 1)
			{
				var cycle = CycleKey.GetValue();
				hint = (cycle.IsValid() ? "[" + cycle.DisplayString() + "] " : "") + "Next unit type (" + (focus + 1) + "/" + groups.Count + ")";
			}

			if (hint.Length > 0)
				DrawText(text, Fit(hint, rb.Width - 20, text), rb.X + 10, rb.Y + 124, Color.FromArgb(255, 210, 210, 210));

			if (CargoBoxVisible)
				DrawCargoBox(CargoBounds, title, text, hovering, mouse);
		}

		void DrawCargoBox(Rectangle cb, SpriteFont title, SpriteFont text, bool hovering, int2 mouse)
		{
			WidgetUtils.DrawPanel(PanelCollection, cb);
			DrawText(title, "Cargo  " + cargoWeight + "/" + cargoMaxWeight, cb.X + 10, cb.Y + 6, Color.White);

			// Tiles for the passengers, then dim ones for the seats still empty.
			var hint = cargoSlots.Count == 0 ? "No passengers" : "";
			var overflow = cargoSlots.Count > CargoCapacity;
			var shown = CargoShown;
			var tiles = Math.Min(CargoCapacity, Math.Max(cargoSlots.Count, cargoMaxWeight));
			for (var i = 0; i < tiles; i++)
			{
				var r = CargoRect(cb, i);
				if (i >= cargoSlots.Count)
				{
					ButtonWidget.DrawBackground(ButtonCollection, r, true, false, false, false);
					continue;
				}

				if (overflow && i >= shown)
				{
					ButtonWidget.DrawBackground(ButtonCollection, r, true, false, false, false);
					var more = "+" + (cargoSlots.Count - shown);
					DrawText(title, more, r.X + (r.Width - title.Measure(more).X) / 2, r.Y + 11, Color.Gray);
					continue;
				}

				var hover = hovering && r.Contains(mouse.X, mouse.Y);
				ButtonWidget.DrawBackground(ButtonCollection, r, false, false, hover, false);

				var passenger = cargoSlots[i].Passenger;
				if (hover)
					hint = DisplayName(passenger) + ": click to unload";

				if (TryGetCameo(passenger, out var sprite, out var palette))
				{
					var scale = Math.Min((r.Width - 4) / sprite.Size.X, (r.Height - 4) / sprite.Size.Y);
					WidgetUtils.DrawSpriteCentered(sprite, palette, new float2(r.X + r.Width / 2f, r.Y + r.Height / 2f), scale);
				}
				else
				{
					var initial = DisplayName(passenger).Substring(0, 1);
					DrawText(title, initial, r.X + (r.Width - title.Measure(initial).X) / 2, r.Y + 11, Color.White);
				}
			}

			// Unload everything.
			var button = UnloadAllRect(cb);
			var buttonHover = hovering && button.Contains(mouse.X, mouse.Y);
			ButtonWidget.DrawBackground(ButtonCollection, button, !cargoCanUnload, false, buttonHover, false);
			var label = "Unload All";
			DrawText(title, label, button.X + (button.Width - title.Measure(label).X) / 2, button.Y + 7, cargoCanUnload ? Color.White : Color.Gray);
			if (buttonHover)
				hint = cargoCanUnload ? "Let every passenger out" : "Can't unload here, or nobody inside";

			if (hint.Length > 0)
				DrawText(text, Fit(hint, cb.Width - 20, text), cb.X + 10, cb.Y + 110, Color.FromArgb(255, 210, 210, 210));
		}
	}
}
