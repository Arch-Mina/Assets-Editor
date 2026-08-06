using System.Collections.Generic;

namespace Assets_Editor
{
    // DigiEditor: tabela de tamanhos de celula de spritesheet, igual ao enum
    // SpriteLayout do client (src/client/spriteappearances.cpp). O indice = o
    // campo "spritetype" do catalog. Antes a tool so entendia 0-3 (32/64); agora
    // cobre 0-35 (ate 384x384), destravando criaturas grandes (ex: 128x128 = 4x4 tiles).
    public static class SpriteSizes
    {
        // sheet e sempre 384x384; cada celula tem estes tamanhos (width, height)
        public const int SheetSize = 384;

        public static readonly (int Width, int Height)[] Sizes = new (int, int)[]
        {
            (32,32),   // 0
            (32,64),   // 1
            (64,32),   // 2
            (64,64),   // 3
            (32,96),   // 4
            (32,128),  // 5
            (32,192),  // 6
            (32,384),  // 7
            (64,96),   // 8
            (64,128),  // 9
            (64,192),  // 10
            (64,384),  // 11
            (96,32),   // 12
            (96,64),   // 13
            (96,96),   // 14
            (96,128),  // 15
            (96,192),  // 16
            (96,384),  // 17
            (128,32),  // 18
            (128,64),  // 19
            (128,96),  // 20
            (128,128), // 21
            (128,192), // 22
            (128,384), // 23
            (192,32),  // 24
            (192,64),  // 25
            (192,96),  // 26
            (192,128), // 27
            (192,192), // 28
            (192,384), // 29
            (384,32),  // 30
            (384,64),  // 31
            (384,96),  // 32
            (384,128), // 33
            (384,192), // 34
            (384,384), // 35
        };

        public static int Count => Sizes.Length;

        public static bool IsValid(int spriteType) => spriteType >= 0 && spriteType < Sizes.Length;

        public static int Width(int spriteType) => IsValid(spriteType) ? Sizes[spriteType].Width : 32;
        public static int Height(int spriteType) => IsValid(spriteType) ? Sizes[spriteType].Height : 32;

        // quantas colunas/linhas de celulas cabem no sheet 384x384
        public static int Columns(int spriteType) => SheetSize / Width(spriteType);
        public static int Rows(int spriteType) => SheetSize / Height(spriteType);

        // rotulo pra UI (combo)
        public static string Label(int spriteType) =>
            $"{Width(spriteType)}x{Height(spriteType)}";

        // lista de rotulos na ordem do indice (pra popular combos: index == spritetype)
        public static List<string> Labels()
        {
            var list = new List<string>();
            for (int i = 0; i < Sizes.Length; i++)
                list.Add($"{i,2}: {Width(i)} x {Height(i)}");
            return list;
        }
    }
}
