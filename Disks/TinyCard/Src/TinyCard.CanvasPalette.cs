// Copyright (c) Jesse Freeman, Pixel Vision 8. All rights reserved.
// Licensed under the Microsoft Public License (MS-PL); see LICENSE.txt in the repository root.
using System.Linq;

namespace PixelVision8.Player
{
    // TinyCard stores palette indexes; current Canvas buffers use 0 for transparent,
    // and palette index + 1 for visible pixels. Keep this conversion local to the disk.
    public static class TinyCardCanvasPalette
    {
        public static int CanvasColor(int color) => color < 0 ? 0 : color + 1;

        public static void PaletteStroke(this Canvas canvas, int color, int size) =>
            canvas.SetStroke(CanvasColor(color), System.Math.Max(0, size));

        public static void PalettePattern(this Canvas canvas, int[] pixels, int width, int height) =>
            canvas.SetPattern(pixels.Select(CanvasColor).ToArray(), width, height);

        public static void PaletteFill(this Canvas canvas, int color, int x = 0, int y = 0,
            int? width = null, int? height = null) => canvas.Fill(CanvasColor(color), x, y, width, height);

        public static void PalettePixels(this Canvas canvas, int x, int y, int width, int height, int[] pixels) =>
            canvas.SetPixels(x, y, width, height, pixels.Select(CanvasColor).ToArray());
    }
}
