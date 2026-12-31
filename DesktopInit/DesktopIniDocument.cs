using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DesktopInit
{
    /// <summary>
    /// Small, dependency-free desktop.ini editor. Unknown sections, keys, comments and
    /// ordering are retained; only explicitly edited entries are rewritten.
    /// </summary>
    public sealed class DesktopIniDocument
    {
        private const string NewLine = "\r\n";

        private sealed class IniLine
        {
            public string Raw;
            public bool IsPair;
            public string Key;
            public string Value;
        }

        private sealed class IniSection
        {
            public string Name;
            public readonly List<IniLine> Lines = new List<IniLine>();
        }

        private readonly List<string> leadingLines = new List<string>();
        private readonly List<IniSection> sections = new List<IniSection>();
        private Encoding encoding;
        private bool writePreamble;

        private DesktopIniDocument(Encoding textEncoding, bool emitPreamble)
        {
            encoding = textEncoding;
            writePreamble = emitPreamble;
        }

        public static DesktopIniDocument CreateNew()
        {
            // New files use Unicode so localized display names work on every supported Windows.
            return new DesktopIniDocument(new UnicodeEncoding(false, true), true);
        }

        public static DesktopIniDocument Load(string path)
        {
            return Parse(File.ReadAllBytes(path));
        }

        public static DesktopIniDocument Parse(byte[] bytes)
        {
            Encoding textEncoding;
            int preambleLength;
            bool emitPreamble = true;

            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                textEncoding = new UTF8Encoding(true);
                preambleLength = 3;
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                textEncoding = new UnicodeEncoding(false, true);
                preambleLength = 2;
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                textEncoding = new UnicodeEncoding(true, true);
                preambleLength = 2;
            }
            else
            {
                // Existing ANSI desktop.ini files are kept in the system code page.
                textEncoding = Encoding.Default;
                preambleLength = 0;
                emitPreamble = false;
            }

            string text = textEncoding.GetString(bytes, preambleLength, bytes.Length - preambleLength);
            DesktopIniDocument document = new DesktopIniDocument(textEncoding, emitPreamble);
            document.ParseText(text);
            return document;
        }

        private void ParseText(string text)
        {
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] rawLines = normalized.Split('\n');
            int lineCount = rawLines.Length;
            if (lineCount > 0 && rawLines[lineCount - 1].Length == 0)
                lineCount --;

            IniSection current = null;
            for (int i = 0; i < lineCount; i ++)
            {
                string raw = rawLines[i];
                string trimmed = raw.Trim();
                if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[trimmed.Length - 1] == ']')
                {
                    current = new IniSection();
                    current.Name = trimmed.Substring(1, trimmed.Length - 2).Trim();
                    sections.Add(current);
                    continue;
                }

                if (current == null)
                {
                    leadingLines.Add(raw);
                    continue;
                }

                int equals = raw.IndexOf('=');
                if (trimmed.Length == 0 || trimmed.StartsWith(";") || trimmed.StartsWith("#") || equals <= 0)
                {
                    current.Lines.Add(new IniLine { Raw = raw });
                    continue;
                }

                current.Lines.Add(new IniLine
                {
                    Raw = raw,
                    IsPair = true,
                    Key = raw.Substring(0, equals).Trim(),
                    Value = raw.Substring(equals + 1).Trim()
                });
            }
        }

        private IniSection FindSection(string name)
        {
            for (int i = sections.Count - 1; i >= 0; i --)
                if (string.Equals(sections[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return sections[i];
            return null;
        }

        private IniSection GetOrCreateSection(string name)
        {
            IniSection section = FindSection(name);
            if (section != null)
                return section;
            section = new IniSection();
            section.Name = name;
            sections.Add(section);
            return section;
        }

        public string Get(string sectionName, string key)
        {
            IniSection section = FindSection(sectionName);
            if (section == null)
                return null;
            for (int i = section.Lines.Count - 1; i >= 0; i --)
            {
                IniLine line = section.Lines[i];
                if (line.IsPair && string.Equals(line.Key, key, StringComparison.OrdinalIgnoreCase))
                    return line.Value;
            }
            return null;
        }

        public void Set(string sectionName, string key, string value)
        {
            if (string.IsNullOrEmpty(sectionName))
                throw new ArgumentException("Section name is required.", "sectionName");
            if (string.IsNullOrEmpty(key) || key.IndexOf('=') >= 0 || key.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                throw new ArgumentException("Invalid desktop.ini key: " + key, "key");
            if (value == null)
                value = string.Empty;
            if (value.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                throw new ArgumentException("desktop.ini values cannot contain line breaks.", "value");

            IniSection section = GetOrCreateSection(sectionName);
            bool updated = false;
            for (int i = 0; i < section.Lines.Count; i ++)
            {
                IniLine line = section.Lines[i];
                if (line.IsPair && string.Equals(line.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    line.Value = value;
                    line.Raw = key + "=" + value;
                    updated = true;
                }
            }
            if (!updated)
            {
                section.Lines.Add(new IniLine { IsPair = true, Key = key, Value = value, Raw = key + "=" + value });
            }
        }

        /// <summary>Removes all entries with the given key from the section.</summary>
        public void Remove(string sectionName, string key)
        {
            IniSection section = FindSection(sectionName);
            if (section == null)
                return;
            for (int i = section.Lines.Count - 1; i >= 0; i --)
            {
                IniLine line = section.Lines[i];
                if (line.IsPair && string.Equals(line.Key, key, StringComparison.OrdinalIgnoreCase))
                    section.Lines.RemoveAt(i);
            }
            RemoveSectionIfBlank(section);
        }

        public void RemoveSection(string sectionName)
        {
            for (int i = sections.Count - 1; i >= 0; i --)
                if (string.Equals(sections[i].Name, sectionName, StringComparison.OrdinalIgnoreCase))
                    sections.RemoveAt(i);
        }

        private void RemoveSectionIfBlank(IniSection section)
        {
            foreach (IniLine line in section.Lines)
            {
                if (line.IsPair || line.Raw.Trim().Length > 0)
                    return;
            }
            sections.Remove(section);
        }

        public bool IsEmpty
        {
            get
            {
                foreach (string line in leadingLines)
                    if (line.Trim().Length > 0)
                        return false;
                foreach (IniSection section in sections)
                {
                    foreach (IniLine line in section.Lines)
                        if (line.IsPair || line.Raw.Trim().Length > 0)
                            return false;
                }
                return true;
            }
        }

        public IEnumerable<string> SectionNames
        {
            get
            {
                foreach (IniSection section in sections)
                    yield return section.Name;
            }
        }

        public string ToIniString()
        {
            List<string> output = new List<string>();
            output.AddRange(leadingLines);
            foreach (IniSection section in sections)
            {
                output.Add("[" + section.Name + "]");
                foreach (IniLine line in section.Lines)
                    output.Add(line.IsPair ? line.Key + "=" + line.Value : line.Raw);
            }
            if (output.Count == 0)
                return string.Empty;
            return string.Join(NewLine, output.ToArray()) + NewLine;
        }

        public void Save(string path)
        {
            string text = ToIniString();
            byte[] content = encoding.GetBytes(text);
            byte[] preamble = writePreamble ? encoding.GetPreamble() : new byte[0];
            byte[] bytes = new byte[preamble.Length + content.Length];
            Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
            Buffer.BlockCopy(content, 0, bytes, preamble.Length, content.Length);

            // CreateFile refuses to overwrite a Hidden/System/ReadOnly file. Temporarily
            // restore a writable attribute set, then put the caller's attributes back.
            FileAttributes original = 0;
            bool restoreAttributes = false;
            if (File.Exists(path))
            {
                original = File.GetAttributes(path);
                FileAttributes writable = (FileAttributes)((int)original & ~((int)(FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly)));
                if ((int)writable == 0)
                    writable = FileAttributes.Normal;
                File.SetAttributes(path, writable);
                restoreAttributes = true;
            }
            try
            {
                File.WriteAllBytes(path, bytes);
            }
            finally
            {
                if (restoreAttributes)
                    File.SetAttributes(path, original);
            }
        }
    }
}
