using System.Text;

namespace GitVisualizer.Git;

/// <summary>Minimal parser for the config file of a repository. Includes are not followed.</summary>
internal sealed class GitConfig
{
    private readonly Dictionary<string, string> _values = [];
    private readonly List<KeyValuePair<string, string>> _all = [];
    private readonly string _text;
    private int _position;

    private GitConfig(string text) => _text = text;

    /// <summary>
    /// The key is section.name or section.subsection.name with section and name in lower case. The last value wins.
    /// </summary>
    public string? this[string key] => _values.GetValueOrDefault(key);

    public IEnumerable<KeyValuePair<string, string>> Values => _values;

    /// <summary>All values of a key that can occur several times.</summary>
    public IEnumerable<string> GetAll(string key) => _all.Where(pair => pair.Key == key).Select(pair => pair.Value);

    public bool GetBool(string key) => this[key]?.ToLowerInvariant() is "true" or "yes" or "on" or "1";

    public static GitConfig Parse(string text)
    {
        var config = new GitConfig(text.TrimStart('﻿').Replace("\r\n", "\n"));
        config.Parse();
        return config;
    }

    private bool AtEnd => _position >= _text.Length;

    private void Parse()
    {
        var section = "";
        while (!AtEnd)
        {
            var c = _text[_position];
            if (char.IsWhiteSpace(c)) _position++;
            else if (c is '#' or ';') SkipLine();
            else if (c == '[') section = ReadSection();
            else ReadValue(section);
        }
    }

    private void SkipLine()
    {
        while (!AtEnd && _text[_position] != '\n') _position++;
    }

    private string ReadWhileNot(string terminators)
    {
        var start = _position;
        while (!AtEnd && !terminators.Contains(_text[_position])) _position++;
        return _text[start.._position];
    }

    private string ReadSection()
    {
        _position++;
        var section = ReadWhileNot("]\"\n").Trim().ToLowerInvariant();
        if (!AtEnd && _text[_position] == '"')
        {
            _position++;
            var subsection = new StringBuilder();
            while (!AtEnd && _text[_position] is not ('"' or '\n'))
            {
                if (_text[_position] == '\\' && _position + 1 < _text.Length) _position++;
                subsection.Append(_text[_position++]);
            }
            section += "." + subsection;
            ReadWhileNot("]\n");
        }
        _position++;
        return section;
    }

    private void ReadValue(string section)
    {
        var key = $"{section}.{ReadWhileNot("=\n#;").Trim().ToLowerInvariant()}";
        if (AtEnd || _text[_position] != '=')
        {
            // A name without a value means true.
            SkipLine();
            Add(key, "true");
            return;
        }

        _position++;
        var value = new StringBuilder();
        var quoted = false;
        var significant = 0; // Length without unquoted whitespace at the end.
        while (!AtEnd && _text[_position] != '\n')
        {
            var c = _text[_position++];
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && c is '#' or ';')
            {
                SkipLine();
                break;
            }
            else if (c == '\\' && !AtEnd)
            {
                c = _text[_position++];
                if (c == '\n') continue; // The value continues in the next line.
                value.Append(c switch { 'n' => '\n', 't' => '\t', 'b' => '\b', _ => c });
            }
            else if (!quoted && char.IsWhiteSpace(c))
            {
                if (value.Length > 0) value.Append(c);
                continue;
            }
            else
            {
                value.Append(c);
            }
            significant = value.Length;
        }
        value.Length = significant;
        Add(key, value.ToString());
    }

    private void Add(string key, string value)
    {
        _values[key] = value;
        _all.Add(new(key, value));
    }
}
