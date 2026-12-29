using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Monocle;

namespace Celeste.Mod.StratJournal;

public partial class OuiStratJournal
{
    public override void Render()
    {
        var page = Position + new Vector2(PageX, PageY);
        var edge = MTN.Journal["edge"];
        edge.Draw(page - new Vector2(edge.Width, 0f));
        MTN.Journal["page"].Draw(page);
        Draw.Rect(page.X + Fold - 1f, page.Y + 40f, 2f, PageBottom - 40f, Rule);
        RenderLeft(page);
        RenderRight(page);
    }

    void RenderLeft(Vector2 page)
    {
        if (authorModeLabel != null) Fit(authorModeLabel, page + new Vector2(LeftX, SearchY / 2f), 0.45f, PaneWidth, Faint);
        var box = page + new Vector2(LeftX, SearchY);
        if (zone == Zone.Search) Draw.Rect(box.X, box.Y, PaneWidth, SearchHeight, typing ? Cursor : Chosen);
        Draw.HollowRect(box.X, box.Y, PaneWidth, SearchHeight, Faint);
        var textAt = box + new Vector2(20f, SearchHeight / 2f);
        if (text.Length > 0 || typing) ActiveFont.Draw(typing ? text + "_" : text, textAt, new Vector2(0f, 0.5f), Vector2.One * 0.6f, Ink);
        else Fit(Dialog.Clean(DialogIds.JournalSearchHintId), textAt, 0.6f, PaneWidth - 40f, Faint);

        for (int i = 0; i < filters.Count; i++)
        {
            var at = page + new Vector2(LeftX, FilterY + FilterHeight * i);
            if (zone == Zone.Filters && filter == i) Draw.Rect(at.X, at.Y, PaneWidth, FilterHeight, Cursor);
            Fit(filters[i].Shown, at + new Vector2(20f, FilterHeight / 2f), 0.5f, PaneWidth - 40f, filters[i].Index > 0 ? Ink : Body);
        }
        Draw.Rect(page.X + LeftX, page.Y + ListY - 20f, PaneWidth, 2f, Rule);

        if (rows.Count == 0)
        {
            string empty = Dialog.Clean(all.Count > 0 ? DialogIds.NoResultsId : StratFetch.Busy ? DialogIds.FetchingId : DialogIds.NoStratsId);
            ActiveFont.Draw(empty, page + new Vector2(LeftX + 20f, ListY + RowHeight / 2f), new Vector2(0f, 0.5f), Vector2.One * 0.55f, Faint);
            return;
        }
        for (int i = scroll; i < Math.Min(rows.Count, scroll + ListRows); i++)
        {
            var r = rows[i];
            var at = page + new Vector2(LeftX, ListY + RowHeight * (i - scroll) + RowHeight / 2f);
            switch (r.Kind)
            {
                case RowKind.Chapter:
                    Fit(r.Text, at + new Vector2(0f, 4f), 0.7f, PaneWidth, Ink);
                    break;
                case RowKind.Checkpoint:
                    Fit(r.Text, at + new Vector2(20f, 4f), 0.5f, PaneWidth - 20f, Faint);
                    break;
                default:
                    if (i == row) Draw.Rect(at.X, at.Y - RowHeight / 2f + 2f, PaneWidth, RowHeight - 4f, zone == Zone.List ? Cursor : Chosen);
                    Fit(r.Text, at + new Vector2(40f, 0f), 0.55f, PaneWidth - 200f, Body);
                    ActiveFont.Draw(r.Count, at + new Vector2(PaneWidth - 20f, 0f), new Vector2(1f, 0.5f), Vector2.One * 0.45f, Faint);
                    break;
            }
        }
        if (rows.Count > ListRows)
        {
            float height = RowHeight * ListRows;
            Draw.Rect(page.X + LeftX + PaneWidth + 12f, page.Y + ListY + height * scroll / rows.Count, 4f, height * ListRows / rows.Count, Faint);
        }
    }

    void RenderRight(Vector2 page)
    {
        if (room == null) return;
        Fit(roomTitle, page + new Vector2(RightX, TitleY), 0.8f, PaneWidth, Ink);
        Fit(roomPlace, page + new Vector2(RightX, PlaceY), 0.5f, PaneWidth, Faint);

        for (int i = 0; i < LabelCount; i++)
        {
            var at = page + new Vector2(RightX, RightItemY(i));
            if (zone == Zone.Right && rightIndex == i) Draw.Rect(at.X - 10f, at.Y - LabelHeight / 2f + 2f, PaneWidth + 20f, LabelHeight - 4f, Cursor);
            else if (stratIndex == i) Draw.Rect(at.X - 10f, at.Y - LabelHeight / 2f + 2f, PaneWidth + 20f, LabelHeight - 4f, Chosen);
            Fit(labels[i], at + new Vector2(10f, 0f), 0.55f, PaneWidth - 20f, stratIndex == i ? Ink : Body);
        }

        float y = StratsY + LabelHeight * LabelCount + (LabelCount > 0 ? 30f : 0f);
        if (preview.Texture is { } picture)
        {
            float scale = Math.Min(PaneWidth / picture.Width, PreviewHeight / picture.Height);
            Draw.SpriteBatch.Draw(picture, page + new Vector2(RightX, y), null, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            y += picture.Height * scale + 20f;
        }
        if (stratTitle != null)
        {
            Fit(stratTitle, page + new Vector2(RightX, y + 20f), 0.75f, PaneWidth, Ink);
            y += 60f;
        }
        float bottom = PageBottom - (watchLabel != null ? WatchHeight : 0f) - 20f;
        foreach (string line in about)
        {
            if (y + LineHeight > bottom) break;
            Fit(line, page + new Vector2(RightX, y + LineHeight / 2f), 0.5f, PaneWidth, Body);
            y += LineHeight;
        }

        if (watchLabel != null)
        {
            var at = page + new Vector2(RightX, RightItemY(LabelCount));
            if (zone == Zone.Right && rightIndex == LabelCount) Draw.Rect(at.X - 10f, at.Y - WatchHeight / 2f + 3f, PaneWidth + 20f, WatchHeight - 6f, Cursor);
            Fit(watchLabel, at + new Vector2(10f, 0f), 0.6f, PaneWidth - 20f, Ink);
        }
    }

    static float Fit(string text, Vector2 at, float scale, float width, Color color)
    {
        float measured = ActiveFont.Measure(text).X * scale;
        if (measured > width) (scale, measured) = (scale * width / measured, width);
        ActiveFont.Draw(text, at, new Vector2(0f, 0.5f), Vector2.One * scale, color);
        return measured;
    }
}
