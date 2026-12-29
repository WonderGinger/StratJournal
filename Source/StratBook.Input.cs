using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;

namespace Celeste.Mod.StratJournal;

public partial class OuiStratJournal
{
    public override void Update()
    {
        base.Update();
        preview.Update();
        if (readAfterFetch && !StratFetch.Busy)
        {
            readAfterFetch = false;
            all = StratList.Entries;
            BuildFilters();
            Refresh();
        }
        if (!Focused) return;
        UpdateMouse();
        if (typing) UpdateTyping();
        else UpdateKeys();
    }

    void UpdateKeys()
    {
        if (Input.MenuJournal.Pressed) { StartTyping(); return; }
        switch (zone)
        {
            case Zone.Search:
                if (Input.MenuConfirm.Pressed) StartTyping();
                else if (Input.MenuDown.Pressed) Focus(Zone.Filters, 0);
                else if (Back) { if (text.Length > 0) ClearSearch(); else Close(); }
                break;
            case Zone.Filters:
                if (Input.MenuUp.Pressed) Focus(filter > 0 ? Zone.Filters : Zone.Search, filter - 1);
                else if (Input.MenuDown.Pressed) { if (filter < filters.Count - 1) Focus(Zone.Filters, filter + 1); else if (row >= 0) Focus(Zone.List, 0); }
                else if (Input.MenuLeft.Pressed) Turn(filters[filter], -1);
                else if (Input.MenuRight.Pressed || Input.MenuConfirm.Pressed) Turn(filters[filter], 1);
                else if (Back) Close();
                break;
            case Zone.List:
                if (Input.MenuUp.Pressed) { if (!MoveRow(-1)) Focus(Zone.Filters, filters.Count - 1); }
                else if (Input.MenuDown.Pressed) MoveRow(1);
                else if ((Input.MenuRight.Pressed || Input.MenuConfirm.Pressed) && room != null) Focus(Zone.Right, 0);
                else if (Back) Close();
                break;
            case Zone.Right:
                if (Input.MenuUp.Pressed && rightIndex > 0) SetRight(rightIndex - 1);
                else if (Input.MenuDown.Pressed && rightIndex < RightCount - 1) SetRight(rightIndex + 1);
                else if (Input.MenuConfirm.Pressed) Pick();
                else if (Input.MenuLeft.Pressed || Back) Focus(Zone.List, 0);
                break;
        }
    }

    static bool Back => Input.MenuCancel.Pressed || Input.ESC.Pressed;

    void Focus(Zone to, int index)
    {
        zone = to;
        if (to == Zone.Filters) filter = Math.Clamp(index, 0, filters.Count - 1);
        if (to == Zone.Right) SetRight(index);
        Audio.Play(SFX.ui_main_roll_up);
    }

    bool MoveRow(int by)
    {
        for (int i = row + by; i >= 0 && i < rows.Count; i += by)
        {
            if (rows[i].Kind != RowKind.Room) continue;
            SelectRow(i);
            return true;
        }
        return false;
    }

    void SelectRow(int i)
    {
        if (i == row) return;
        row = i;
        Audio.Play(SFX.ui_world_journal_heart_roll);
        ShowRow();
    }

    void EnsureVisible(int i)
    {
        int top = i;
        while (top > 0 && rows[top - 1].Kind != RowKind.Room && i - top < 2) top--;
        if (top < scroll) scroll = top;
        else if (i >= scroll + ListRows) scroll = i - ListRows + 1;
    }

    void SetRight(int index)
    {
        rightIndex = Math.Clamp(index, 0, Math.Max(0, RightCount - 1));
        if (rightIndex < LabelCount && rightIndex != stratIndex) ShowStrat(rightIndex);
    }

    void Pick()
    {
        if (rightIndex < LabelCount)
        {
            ShowStrat(rightIndex);
            SetRight(LabelCount);
            Audio.Play(SFX.ui_main_button_select);
        }
        else if (watchLabel != null && StratWatch.Watch(room.Strats[stratIndex], Return()))
        {
            Audio.Play(SFX.ui_main_button_select);
            Focused = false;
        }
    }

    Action<Level> Return()
    {
        var place = new Place(text, query.Chapter, query.Category, room.Strats[stratIndex].Path);
        return level => OpenFrom(level, place);
    }

    void UpdateMouse()
    {
        var mouse = MInput.Mouse;
        var at = mouse.Position - Position - new Vector2(PageX, PageY);
        if (mouse.WheelDelta != 0 && at.X < Fold)
            scroll = Math.Clamp(scroll - Math.Sign(mouse.WheelDelta) * 3, 0, Math.Max(0, rows.Count - ListRows));
        bool click = mouse.PressedLeftButton, back = mouse.PressedRightButton;
        if (!mouse.WasMoved && !click && !back) return;

        if (Inside(at, LeftX, SearchY, PaneWidth, SearchHeight))
        {
            if (click) StartTyping();
            return;
        }
        if (typing)
        {
            if (!click) return;
            StopTyping();
        }

        for (int i = 0; i < filters.Count; i++)
        {
            if (!Inside(at, LeftX, FilterY + FilterHeight * i, PaneWidth, FilterHeight)) continue;
            (zone, filter) = (Zone.Filters, i);
            if (click || back) Turn(filters[i], click ? 1 : -1);
            return;
        }
        if (Inside(at, LeftX, ListY, PaneWidth, RowHeight * ListRows))
        {
            int i = scroll + (int)((at.Y - ListY) / RowHeight);
            if (i < rows.Count && rows[i].Kind == RowKind.Room)
            {
                zone = Zone.List;
                SelectRow(i);
                if (click) Focus(Zone.Right, 0);
            }
            return;
        }
        for (int i = 0; i < RightCount; i++)
        {
            if (!Inside(at, RightX, RightItemY(i) - RightItemHeight(i) / 2f, PaneWidth, RightItemHeight(i))) continue;
            if (zone != Zone.Right || rightIndex != i) { zone = Zone.Right; SetRight(i); }
            if (click) Pick();
            return;
        }
    }

    static bool Inside(Vector2 at, float x, float y, float width, float height) =>
        at.X >= x && at.X < x + width && at.Y >= y && at.Y < y + height;

    float RightItemY(int i) => i < LabelCount
        ? StratsY + LabelHeight * (i + 0.5f)
        : PageBottom - WatchHeight * 0.5f;

    float RightItemHeight(int i) => i < LabelCount ? LabelHeight : WatchHeight;

    void StartTyping()
    {
        zone = Zone.Search;
        if (typing) return;
        typing = true;
        Audio.Play(SFX.ui_main_button_toggle_on);
        commandsEnabled = Engine.Commands.Enabled;
        Engine.Commands.Enabled = false;
        typed.Clear();
        TextInput.OnInput += OnTextInput;
    }

    void StopTyping()
    {
        if (!typing) return;
        typing = false;
        TextInput.OnInput -= OnTextInput;
        typed.Clear();
        MInput.Disabled = false;
        Engine.Commands.Enabled = commandsEnabled;
        Audio.Play(SFX.ui_main_button_toggle_off);
    }

    void OnTextInput(char c)
    {
        if (typing) typed.Enqueue(c);
    }

    // as Everest's text box: a key that typed something isn't also a menu button
    void UpdateTyping()
    {
        bool consumed = false;
        while (typed.Count > 0)
        {
            char c = typed.Dequeue();
            if (c == '\b')
            {
                if (text.Length > 0) { text = text.Substring(0, text.Length - 1); Audio.Play(SFX.ui_main_rename_entry_backspace); Search(); }
                consumed = true;
            }
            else if (!char.IsControl(c))
            {
                if (ActiveFont.FontSize.Characters.ContainsKey(c) && ActiveFont.Measure(text + c).X * 0.6f < PaneWidth - 60f)
                {
                    text += c;
                    Audio.Play(SFX.ui_main_rename_entry_char);
                    Search();
                }
                else Audio.Play(SFX.ui_main_button_invalid);
                consumed = true;
            }
        }
        MInput.Disabled = consumed;
        if (consumed)
        {
            foreach (var input in MInput.VirtualInputs)
                if (input is VirtualButton button) button.ConsumePress();
            return;
        }
        if (Input.MenuConfirm.Pressed && row >= 0) { StopTyping(); Focus(Zone.List, 0); }
        else if (Input.MenuDown.Pressed) { StopTyping(); Focus(Zone.Filters, 0); }
        else if (Back && text.Length > 0) ClearSearch();
        else if (Back || Input.MenuConfirm.Pressed) StopTyping();
    }

    void Search()
    {
        query.Text = text;
        Refresh();
    }

    void ClearSearch()
    {
        text = "";
        Audio.Play(SFX.ui_main_rename_entry_backspace);
        Search();
    }
}
