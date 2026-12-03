using MediaToolkit;
using MediaToolkit.Model;
using System;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace Retro_Achievement_Tracker.Models
{
    class MediaHelper
    {
        internal static string HexConverter(Color color)
        {
            return "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");
        }

        internal static decimal GetVideoWidth(string input)
        {
            if (File.Exists(input))
            {
                var inputFile = new MediaFile { Filename = input };
                using (var engine = new Engine())
                {
                    engine.GetMetadata(inputFile);
                }
                // Metadata is null when MediaToolkit can't parse the file (NullReferenceException in issue #35).
                var frameSize = inputFile.Metadata?.VideoData?.FrameSize;
                int x = frameSize?.IndexOf("x") ?? -1;

                return x > 0 ? Convert.ToInt32(frameSize.Substring(0, x)) : 0;
            }
            return 0;
        }

        internal static int GetVideoDuration(string input)
        {
            if (File.Exists(input))
            {
                var inputFile = new MediaFile { Filename = input };

                using (var engine = new Engine())
                {
                    engine.GetMetadata(inputFile);
                }
                return Convert.ToInt32(inputFile.Metadata.Duration.TotalMilliseconds, CultureInfo.CurrentCulture);
            }
            return 0;
        }
    }
}
