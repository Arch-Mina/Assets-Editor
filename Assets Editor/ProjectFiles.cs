using Google.Protobuf;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

internal static class ProjectFiles
{
    internal static async Task CreateAsync(PresetSettings preset, bool legacy, uint datSignature, uint sprSignature)
    {
        var folder = Directory.CreateDirectory(preset.ClientPath);
        if (folder.EnumerateFileSystemInfos().Any())
            throw new IOException("The project folder must be empty.");

        var staging = folder.CreateSubdirectory(Path.GetRandomFileName());
        var created = new List<string>();
        try
        {
            if (legacy)
                await CreateLegacyAsync(staging.FullName, preset, datSignature, sprSignature);
            else
                await Task.Run(() => CreateAssets(staging.FullName));

            foreach (var file in staging.EnumerateFiles())
            {
                string destination = Path.Combine(folder.FullName, file.Name);
                file.MoveTo(destination);
                created.Add(destination);
            }
        }
        catch
        {
            foreach (string file in created)
                File.Delete(file);
            throw;
        }
        finally
        {
            foreach (var file in staging.EnumerateFiles())
                file.Delete();
            staging.Delete();
        }
    }

    private static async Task CreateLegacyAsync(string directory, PresetSettings preset, uint datSignature, uint sprSignature)
    {
        string datFile = Path.Combine(directory, "Tibia.dat");
        string sprFile = Path.Combine(directory, "Tibia.spr");
        if (!LegacyAppearance.WriteLegacyDat(datFile, datSignature, new Appearances(), preset.Version))
            throw new IOException("Could not create Tibia.dat.");

        await Sprite.CompileSpritesAsync(sprFile, new SpriteStorage(), preset.Transparent, sprSignature, null, preset.Extended);
        Utils.WritePresetToOtfi(Path.Combine(directory, "Tibia.otfi"), in preset, datFile, sprFile, preset.Transparent);
    }

    private static void CreateAssets(string directory)
    {
        const string appearancesFile = "appearances.dat";
        using (var stream = File.Create(Path.Combine(directory, appearancesFile)))
            new Appearances().WriteTo(stream);

        // New appearances reference sprite 0, so the first sheet must contain a transparent sprite.
        using var bitmap = new Bitmap(DatEditor.SprSheetWidth, DatEditor.SprSheetHeight);
        string sheetFile = directory;
        LZMA.ExportLzmaFile(bitmap, ref sheetFile);
        var layout = DatEditor.GetSpriteLayout(0);
        DatEditor.WriteCatalog(directory,
        [
            new MainWindow.Catalog { Type = "appearances", File = appearancesFile },
            new MainWindow.Catalog
            {
                Type = "sprite",
                File = sheetFile,
                SpriteType = 0,
                FirstSpriteid = 0,
                LastSpriteid = layout.Cols * layout.Rows - 1,
                Area = 0
            }
        ]);
    }
}
