using System;
using System.Globalization;
using System.IO;
using PixelVision8.Player;

namespace PixelVision8.Runner
{
    public static class Program
    {

        [STAThread]
        public static void Main(string[] args)
        {
            // Fix a bug related to parsing numbers in Europe, among other things
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

            var root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Content");

            // Load and game errors are shown on the runner's built-in error screen (SingleGameRunner)
            using (var game = new CSharpRunner(root, typeof(CustomGameChip).ToString()))
            {
                game.Run();
            }

        }
    }

}
