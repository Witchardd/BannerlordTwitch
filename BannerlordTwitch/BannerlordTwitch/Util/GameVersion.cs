using System.IO;
using System;
using System.Xml;
using TaleWorlds.Library;

namespace BannerlordTwitch.Util
{
    public static class GameVersion
    {
        public static string GameVersionString { get; private set; }
        public static string ShortGameVersionString { get; private set; }

        public static bool IsVersion(string version) => GameVersionString?.Contains(version) ?? false;

        public static bool HasVersionPrefix(string versionPrefix) =>
            GameVersionString?.StartsWith(versionPrefix, StringComparison.OrdinalIgnoreCase) ?? false;

        private static string ToShortVersionString(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                return version;
            }

            int startIndex = version.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            string prefix = startIndex == 1 ? version.Substring(0, 1) : string.Empty;
            string[] parts = version.Substring(startIndex).Split('.');
            int segmentCount = Math.Min(3, parts.Length);

            return segmentCount > 0
                ? prefix + string.Join(".", parts, 0, segmentCount)
                : version;
        }

        static GameVersion()
        {
            var xmlDocument = new XmlDocument();
            xmlDocument.LoadXml(VirtualFolders.GetFileContent(Path.Combine(BasePath.Name, "Parameters", "Version.xml")));
            GameVersionString = xmlDocument.SelectSingleNode("Version")?.SelectSingleNode("Singleplayer")?.Attributes?["Value"]?.InnerText;
            ShortGameVersionString = ToShortVersionString(GameVersionString);
        }
    }
}
