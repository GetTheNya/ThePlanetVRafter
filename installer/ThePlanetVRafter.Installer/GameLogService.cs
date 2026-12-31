using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ThePlanetVRafter.Installer
{
    public enum GameLogLevel
    {
        Fatal,
        Error,
        Warning,
        Message,
        Info,
        Debug,
        Other
    }

    public sealed class GameLogEntry
    {
        public int StartLineNumber { get; set; }
        public GameLogLevel Level { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
        public string RawText { get; set; }
        public bool IsContinuation { get; set; }
    }

    public sealed class GameLogSnapshot
    {
        public bool GameFolderValid { get; set; }
        public bool BepInExFolderExists { get; set; }
        public bool FileExists { get; set; }
        public string LogFilePath { get; set; }
        public long FileSizeBytes { get; set; }
        public DateTime LastWriteTimeUtc { get; set; }
        public bool WasTruncated { get; set; }
        public int MaxReadBytes { get; set; }
        public string ReadError { get; set; }
        public IReadOnlyList<GameLogEntry> Entries { get; set; } = Array.Empty<GameLogEntry>();
        public int FatalCount { get; set; }
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
        public int MessageCount { get; set; }
        public int InfoCount { get; set; }
        public int DebugCount { get; set; }
        public int OtherCount { get; set; }
    }

    public static class GameLogService
    {
        public const string RelativeLogPath = @"BepInEx\LogOutput.log";
        public const int DefaultMaxReadBytes = 2 * 1024 * 1024;
        private const int MaxContinuationLinesPerEntry = 80;

        private static readonly Regex BepInExLineRegex = new Regex(
            @"^\[(?<level>Fatal|Error|Warning|Message|Info|Debug)\s*:(?<source>[^\]]+)\]\s?(?<message>.*)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static bool IsModSource(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
                return false;

            return source.IndexOf("The Planet VRafter", StringComparison.OrdinalIgnoreCase) >= 0
                || source.IndexOf("ThePlanetVRafter", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string GetLogFilePath(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir))
                return null;

            return Path.Combine(gameDir.Trim(), RelativeLogPath);
        }

        public static bool TryGetFileStamp(
            string gameDir,
            out string logPath,
            out bool exists,
            out long length,
            out DateTime lastWriteUtc)
        {
            logPath = GetLogFilePath(gameDir);
            exists = false;
            length = 0;
            lastWriteUtc = DateTime.MinValue;

            if (string.IsNullOrEmpty(logPath))
                return false;

            try
            {
                var fi = new FileInfo(logPath);
                exists = fi.Exists;
                if (exists)
                {
                    length = fi.Length;
                    lastWriteUtc = fi.LastWriteTimeUtc;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static GameLogSnapshot LoadLog(string gameDir, int maxBytes = DefaultMaxReadBytes)
        {
            if (maxBytes <= 0)
                maxBytes = DefaultMaxReadBytes;

            var snapshot = new GameLogSnapshot
            {
                MaxReadBytes = maxBytes
            };

            if (!InstallerService.IsValidGameFolder(gameDir))
            {
                snapshot.GameFolderValid = false;
                return snapshot;
            }

            string trimmedDir = gameDir.Trim();
            string logPath = GetLogFilePath(trimmedDir);
            snapshot.GameFolderValid = true;
            snapshot.LogFilePath = logPath;
            snapshot.BepInExFolderExists = Directory.Exists(Path.Combine(trimmedDir, "BepInEx"));

            if (!File.Exists(logPath))
            {
                snapshot.FileExists = false;
                return snapshot;
            }

            snapshot.FileExists = true;

            try
            {
                string text;
                using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    snapshot.FileSizeBytes = fs.Length;
                    snapshot.LastWriteTimeUtc = File.GetLastWriteTimeUtc(logPath);

                    if (fs.Length > maxBytes)
                    {
                        snapshot.WasTruncated = true;
                        fs.Seek(-maxBytes, SeekOrigin.End);
                    }

                    long remaining = fs.Length - fs.Position;
                    int toRead = remaining > maxBytes ? maxBytes : (int)remaining;
                    byte[] buffer = new byte[toRead];
                    int totalRead = 0;
                    while (totalRead < toRead)
                    {
                        int read = fs.Read(buffer, totalRead, toRead - totalRead);
                        if (read <= 0)
                            break;
                        totalRead += read;
                    }

                    int startOffset = 0;
                    if (snapshot.WasTruncated && totalRead > 0)
                    {
                        int firstLf = Array.IndexOf(buffer, (byte)'\n', 0, totalRead);
                        if (firstLf >= 0 && firstLf + 1 <= totalRead)
                            startOffset = firstLf + 1;
                    }

                    text = Encoding.UTF8.GetString(buffer, startOffset, totalRead - startOffset);
                }

                IReadOnlyList<GameLogEntry> entries = ParseLogText(text);
                snapshot.Entries = entries;

                foreach (GameLogEntry entry in entries)
                {
                    if (entry.IsContinuation)
                        continue;

                    switch (entry.Level)
                    {
                        case GameLogLevel.Fatal:
                            snapshot.FatalCount++;
                            break;
                        case GameLogLevel.Error:
                            snapshot.ErrorCount++;
                            break;
                        case GameLogLevel.Warning:
                            snapshot.WarningCount++;
                            break;
                        case GameLogLevel.Message:
                            snapshot.MessageCount++;
                            break;
                        case GameLogLevel.Info:
                            snapshot.InfoCount++;
                            break;
                        case GameLogLevel.Debug:
                            snapshot.DebugCount++;
                            break;
                        default:
                            snapshot.OtherCount++;
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                snapshot.ReadError = ex.Message;
            }

            return snapshot;
        }

        public static IReadOnlyList<GameLogEntry> ParseLogText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return Array.Empty<GameLogEntry>();

            if (text[0] == '\uFEFF')
                text = text.Substring(1);

            if (text.Length == 0)
                return Array.Empty<GameLogEntry>();

            var entries = new List<GameLogEntry>();
            GameLogEntry current = null;
            StringBuilder currentMessage = null;
            StringBuilder currentRaw = null;
            int continuationCount = 0;

            void FlushCurrent()
            {
                if (current == null)
                    return;

                if (currentMessage != null)
                    current.Message = currentMessage.ToString();
                if (currentRaw != null)
                    current.RawText = currentRaw.ToString();

                entries.Add(current);
                current = null;
                currentMessage = null;
                currentRaw = null;
                continuationCount = 0;
            }

            int pos = 0;
            int lineNumber = 0;
            int len = text.Length;

            while (pos < len)
            {
                lineNumber++;
                int lineStart = pos;
                while (pos < len && text[pos] != '\r' && text[pos] != '\n')
                    pos++;

                string line = text.Substring(lineStart, pos - lineStart);

                if (pos < len)
                {
                    if (text[pos] == '\r' && pos + 1 < len && text[pos + 1] == '\n')
                        pos += 2;
                    else
                        pos++;
                }

                Match m = BepInExLineRegex.Match(line);
                if (m.Success)
                {
                    FlushCurrent();

                    GameLogLevel level = ParseLevel(m.Groups["level"].Value);
                    string source = m.Groups["source"].Value.Trim();
                    string message = m.Groups["message"].Value;

                    current = new GameLogEntry
                    {
                        StartLineNumber = lineNumber,
                        Level = level,
                        Source = source,
                        Message = message,
                        RawText = line,
                        IsContinuation = false
                    };
                    currentMessage = null;
                    currentRaw = null;
                    continuationCount = 0;
                }
                else if (current != null && current.Level != GameLogLevel.Other)
                {
                    if (continuationCount < MaxContinuationLinesPerEntry)
                    {
                        if (currentMessage == null)
                            currentMessage = new StringBuilder(current.Message);
                        if (currentRaw == null)
                            currentRaw = new StringBuilder(current.RawText);

                        currentMessage.Append('\n').Append(line);
                        currentRaw.Append("\r\n").Append(line);
                        continuationCount++;
                    }
                    else
                    {
                        GameLogLevel contLevel = current.Level;
                        string contSource = current.Source;
                        FlushCurrent();

                        current = new GameLogEntry
                        {
                            StartLineNumber = lineNumber,
                            Level = contLevel,
                            Source = contSource,
                            Message = line,
                            RawText = line,
                            IsContinuation = true
                        };
                        currentMessage = null;
                        currentRaw = null;
                        continuationCount = 0;
                    }
                }
                else
                {
                    FlushCurrent();
                    entries.Add(new GameLogEntry
                    {
                        StartLineNumber = lineNumber,
                        Level = GameLogLevel.Other,
                        Source = string.Empty,
                        Message = line,
                        RawText = line,
                        IsContinuation = false
                    });
                }
            }

            FlushCurrent();
            return entries;
        }

        private static GameLogLevel ParseLevel(string levelText)
        {
            if (string.Equals(levelText, "Fatal", StringComparison.OrdinalIgnoreCase))
                return GameLogLevel.Fatal;
            if (string.Equals(levelText, "Error", StringComparison.OrdinalIgnoreCase))
                return GameLogLevel.Error;
            if (string.Equals(levelText, "Warning", StringComparison.OrdinalIgnoreCase))
                return GameLogLevel.Warning;
            if (string.Equals(levelText, "Message", StringComparison.OrdinalIgnoreCase))
                return GameLogLevel.Message;
            if (string.Equals(levelText, "Info", StringComparison.OrdinalIgnoreCase))
                return GameLogLevel.Info;
            if (string.Equals(levelText, "Debug", StringComparison.OrdinalIgnoreCase))
                return GameLogLevel.Debug;
            return GameLogLevel.Other;
        }

        public static string OpenLogFile(string gameDir)
        {
            if (!InstallerService.IsValidGameFolder(gameDir))
                return "Select a valid game folder first.";

            string logPath = GetLogFilePath(gameDir);
            if (!string.IsNullOrEmpty(logPath) && File.Exists(logPath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = logPath,
                        UseShellExecute = true
                    });
                    return "Opened LogOutput.log.";
                }
                catch (Exception ex)
                {
                    return "Could not open LogOutput.log: " + ex.Message;
                }
            }

            return DiagnosticsService.OpenLogsFolder(gameDir);
        }

        public static string FormatFileSize(long bytes)
        {
            if (bytes < 0)
                bytes = 0;

            if (bytes < 1024)
                return string.Format(CultureInfo.InvariantCulture, "{0} B", bytes);

            double kb = bytes / 1024.0;
            if (kb < 1024.0)
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", kb);

            double mb = kb / 1024.0;
            return string.Format(CultureInfo.InvariantCulture, "{0:0.00} MB", mb);
        }
    }
}
