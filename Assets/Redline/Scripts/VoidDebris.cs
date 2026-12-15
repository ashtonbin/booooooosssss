using UnityEngine;

namespace Redline
{
    // One texel is roughly the size of a cell on Chainsmoker. The same ink
    // mask is read by the road, detached fragments and the centre hit test.
    static class VoidDebris
    {
        const int Size = 12;
        public const int Count = 4;
        static readonly string[] Rows = {
            ".....3......", "....32....3.", "....32...32.", "...322..321.",
            ".332211321..", "..3211111...", "..211112223.", ".31121111...",
            "..11.211....", "..1..211....", "......11....", "......1.....",

            "........33..", "......3321..", "....33211...", "...3211...3.",
            "..321..3332.", ".321113221..", "..211111....", "...11112....",
            ".3311..2....", ".21....21...", ".......11...", "........1...",

            "..3.........", "..23........", "..123....33.", "...12333321.",
            ".332211122..", "..2211111...", "...111112233", "..33221111..",
            ".32211..11..", ".211....1...", "11..........", "1...........",

            "......3.....", ".....32.....", "....321..33.", "...321.3321.",
            "..3211321...", ".32111121...", "...2111123..", "....112..23.",
            "...2111...1.", "..211.1.....", "..11........", ".1.........."
        };

        public static bool Solid(int tile, float u, float v)
        {
            int x = Mathf.FloorToInt((u + 1) * (Size / 2));
            int y = Mathf.FloorToInt((v + 1) * (Size / 2));
            return x >= 0 && x < Size && y >= 0 && y < Size && Rows[tile * Size + Size-1-y][x] != '.';
        }

        public static Texture2D Atlas()
        {
            var map = new Texture2D(Size, Size * Count, TextureFormat.R8, false, true) {
                name = "Void fragments", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var pixels = new byte[Size * Size * Count];
            for (int row = 0; row < Rows.Length; row++)
            {
                string ink = Rows[row + Size - 1 - 2 * (row % Size)];
                for (int x = 0; x < Size; x++)
                    if (ink[x] != '.') pixels[row * Size + x] = (byte)((ink[x] - '0') * 85);
            }
            map.SetPixelData(pixels, 0);
            map.Apply(false, true);
            return map;
        }
    }
}
