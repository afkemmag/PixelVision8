//   
// Copyright (c) Jesse Freeman, Pixel Vision 8. All rights reserved.  
//  
// Licensed under the Microsoft Public License (MS-PL) except for a few
// portions of the code. See LICENSE file in the project root for full 
// license information. Third-party libraries used by Pixel Vision 8 are 
// under their own licenses. Please refer to those libraries for details 
// on the license they use.
// 
// Contributors
// --------------------------------------------------------
// This is the official list of Pixel Vision 8 contributors:
//  
// Jesse Freeman - @JesseFreeman
// Christina-Antoinette Neofotistou @CastPixel
// Christer Kaitila - @McFunkypants
// Pedro Medeiros - @saint11
// Shawn Rakowski - @shwany
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using PixelVision8.Player;

namespace PixelVision8.Runner
{
    /// <summary>
    ///     An error whose message is already written for the player, so the error screen shows it as is.
    /// </summary>
    public class GameLoadException : Exception
    {
        public GameLoadException(string message) : base(message)
        {
        }
    }

    /// <summary>
    ///     Base class for the Lua, C# and Roslyn runners. They play one game folder and have no Pixel Vision OS or
    ///     ErrorTool, so when loading, updating or drawing the game throws, they swap in a small built-in error screen
    ///     instead of letting the exception close the window.
    /// </summary>
    public class SingleGameRunner : GameRunner
    {
        public SingleGameRunner(string rootPath) : base(rootPath)
        {
        }

        /// <summary>
        ///     The text of the last error shown on the error screen, or null if none was shown.
        /// </summary>
        public string ErrorMessage { get; private set; }

        /// <summary>
        ///     Shown under the error. Runners that can reload say how.
        /// </summary>
        protected virtual string ErrorHint => "Fix the game and restart the runner.";

        protected bool ShowingError => ActiveEngine?.GameChip is ErrorScreenChip;

        /// <summary>
        ///     Ctrl+R or Ctrl+4 (left or right Ctrl), checked when R or 4 is released.
        /// </summary>
        protected static bool ReloadRequested(KeyboardInputChip keyboard)
        {
            if (keyboard == null) return false;

            return (keyboard.GetKeyDown(Keys.LeftControl) || keyboard.GetKeyDown(Keys.RightControl)) &&
                   (keyboard.GetKeyUp(Keys.R) || keyboard.GetKeyUp(Keys.D4));
        }

        protected virtual string DescribeError(Exception error)
        {
            while (error is TargetInvocationException && error.InnerException != null)
                error = error.InnerException;

            return error is GameLoadException ? error.Message : error.GetType().Name + ": " + error.Message;
        }

        /// <summary>
        ///     The runner copies the default fonts into its Content folder next to the game files.
        /// </summary>
        protected virtual IEnumerable<string> ErrorFontFiles()
        {
            return Directory.Exists(RootPath)
                ? Directory.EnumerateFiles(RootPath, "*.font.png")
                : Enumerable.Empty<string>();
        }

        /// <summary>
        ///     Logs the error and replaces the running game with the error screen.
        /// </summary>
        public virtual void ShowError(Exception error)
        {
            ErrorMessage = DescribeError(error);

            Console.WriteLine("Game error: " + ErrorMessage);
            Console.WriteLine(error);

            TmpEngine = ErrorScreenChip.CreateEngine(ErrorMessage, ErrorHint, ErrorFontFiles());

            RunGame();
        }

        protected override void Update(GameTime gameTime)
        {
            // An error thrown by the error screen itself is a runner bug, so let it surface.
            try
            {
                base.Update(gameTime);
            }
            catch (Exception e) when (!ShowingError)
            {
                ShowError(e);
            }
        }

        protected override void Draw(GameTime gameTime)
        {
            try
            {
                base.Draw(gameTime);
            }
            catch (Exception e) when (!ShowingError)
            {
                ShowError(e);
            }
        }
    }

    /// <summary>
    ///     A game chip that clears the display and writes an error message with the default font.
    /// </summary>
    public class ErrorScreenChip : GameChip
    {
        public const string Title = "GAME ERROR";

        private const int Margin = 8;
        private const int LineHeight = 10;

        // Font pixels are colour id 1, the same colour as the cleared background (the display maps id 0 to the
        // background colour, Color(0)). Shift them to Color(15), the light colour the game templates draw text in.
        private const int TextColorOffset = 15;

        private readonly string _font;
        private string[] _lines;

        public string Message { get; }
        public string Hint { get; }

        public ErrorScreenChip(string message, string hint, string font)
        {
            Message = message ?? "";
            Hint = hint ?? "";
            _font = font;
        }

        /// <summary>
        ///     Builds an engine that shows the message. It only needs the font files, so it still works when the game
        ///     folder could not be read.
        /// </summary>
        public static PixelVision CreateEngine(string message, string hint, IEnumerable<string> fontFiles)
        {
            var fonts = fontFiles?.ToArray() ?? new string[0];
            var fontNames = fonts.Select(f => Path.GetFileName(f).Split('.').First()).ToArray();
            var font = fontNames.Contains("large") ? "large" : fontNames.FirstOrDefault();

            var engine = new PixelVision(new[]
            {
                typeof(ColorChip).FullName,
                typeof(SpriteChip).FullName,
                typeof(FontChip).FullName
            });

            // The font parser reads the game chip's mask color, and the game must draw before the display flushes.
            engine.ActivateChip("GameChip", new ErrorScreenChip(message, hint, font));
            engine.GetChip(typeof(DisplayChip).FullName);
            engine.GetChip(typeof(KeyboardInputChip).FullName);

            if (fonts.Length > 0)
            {
                // Decode the PNG in code so the error screen does not depend on the graphics device.
                var fileHelper = new FileLoadHelper();
                var loader = new Loader(fileHelper, new PNGFileReader(fileHelper));
                loader.ParseFiles(fonts, engine);
                loader.LoadAll();
            }

            return engine;
        }

        /// <summary>
        ///     The wrapped lines drawn on screen.
        /// </summary>
        public string[] Lines
        {
            get
            {
                if (_lines == null)
                {
                    var columns = Math.Max(1, (DisplayChip.Width - Margin * 2) / Constants.SpriteSize);
                    var text = Title + "\n\n" + Message.Replace("\r\n", "\n").Replace('\t', ' ') + "\n\n" + Hint;
                    _lines = WordWrap(text, columns).Split('\n');
                }

                return _lines;
            }
        }

        public override void Draw()
        {
            Clear();

            if (_font == null) return;

            var y = Margin;
            foreach (var line in Lines)
            {
                if (y + Constants.SpriteSize > DisplayChip.Height) break;

                DrawText(line, Margin, y, DrawMode.Sprite, _font, TextColorOffset);
                y += LineHeight;
            }
        }
    }
}
