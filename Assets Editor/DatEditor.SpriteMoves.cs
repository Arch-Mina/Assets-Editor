using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;

namespace Assets_Editor;

public partial class DatEditor
{
    private bool SwapSprites(Dictionary<uint, uint> moves)
    {
        try
        {
            if (moves.Keys.Any(id => !MainWindow.SprLists.ContainsKey((int)id)))
                throw new InvalidOperationException("The selected range contains missing sprites.");
            var streams = moves.Keys.ToDictionary(id => id, GetPreviewSpriteStream);
            if (IsModern)
                StageSpriteMoves(moves, streams);
            foreach (var (from, to) in moves)
                MainWindow.SprLists[(int)to] = streams[from];
        }
        catch (Exception error)
        {
            ErrorManager.ShowError($"Cannot move sprites. {error.Message}");
            return false;
        }
        spriteThumbnails.Clear();
        thumbnails.Clear();
        InternalUpdateThingPreview();
        return true;
    }

    private void StageSpriteMoves(Dictionary<uint, uint> moves, Dictionary<uint, MemoryStream> streams)
    {
        var sheets = moves.Keys.ToDictionary(id => id, id => GetSheetData(id)
            ?? throw new InvalidOperationException($"Missing sheet for sprite {id}."));
        var reserved = CreateReservedSpriteSheetFileNames();
        var staged = new Dictionary<MainWindow.Catalog, MainWindow.Catalog>();
        foreach (var batch in moves.GroupBy(pair => sheets[pair.Value]))
        {
            var sheet = batch.Key;
            var layout = GetSpriteLayout(sheet.SpriteType);
            using var source = sheet.LoadSpriteSheet();
            using var bitmap = new Bitmap(source.Width, source.Height);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.DrawImageUnscaled(source, 0, 0);
                foreach (var (from, to) in batch)
                {
                    if (sheets[from].SpriteType != sheet.SpriteType)
                        throw new InvalidOperationException("Choose sprite slots of the same size.");
                    int slot = (int)to - sheet.FirstSpriteid;
                    using var copy = new MemoryStream(streams[from].ToArray());
                    using var tile = new Bitmap(copy);
                    graphics.DrawImageUnscaled(tile, slot % layout.Cols * layout.SpriteSizeX,
                        slot / layout.Cols * layout.SpriteSizeY);
                }
            }
            // Keep the live catalog intact until every affected sheet is encoded.
            var pending = new MainWindow.Catalog { File = sheet.File, PendingSheetData = sheet.PendingSheetData };
            StageSpriteSheet(pending, bitmap, reserved);
            staged.Add(sheet, pending);
        }
        foreach (var (sheet, pending) in staged)
        {
            sheet.File = pending.File;
            sheet.PendingSheetData = pending.PendingSheetData;
        }
    }
}
