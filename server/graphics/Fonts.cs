#nullable enable
using SkiaSharp;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Maps.Graphics {
  /// <summary>Finds installed fonts for the bitmap and PDF renderers.</summary>
  internal static class Fonts {
    private static readonly string[] s_defaults = { "Arial", "Liberation Sans" };
    private static readonly ConcurrentDictionary<(string families, bool bold, bool italic), SKTypeface> s_typefaces = new();

    /// <summary>The first of the font's families that is installed.</summary>
    public static SKTypeface Typeface(AbstractFont font) =>
        s_typefaces.GetOrAdd((font.Families, font.Bold, font.Italic), key => {
          SKFontStyle style = Style(key.bold, key.italic);
          IEnumerable<string> families = key.families.Split(',').Select(f => f.Trim()).Concat(s_defaults);
          foreach (string family in families) {
            SKTypeface? typeface = SKTypeface.FromFamilyName(family, style);
            // An unknown name gives the system's default font, not null.
            if (typeface != null && typeface.FamilyName.Equals(family, StringComparison.OrdinalIgnoreCase))
              return typeface;
          }
          return SKTypeface.FromFamilyName(null, style) ?? SKTypeface.Default;
        });

    /// <summary>As above, or another installed font if that one lacks a character in the text.</summary>
    public static SKTypeface Typeface(AbstractFont font, string text) {
      SKTypeface typeface = Typeface(font);
      if (typeface.ContainsGlyphs(text))
        return typeface;
      foreach (var rune in text.EnumerateRunes()) {
        if (!typeface.ContainsGlyph(rune.Value))
          return SKFontManager.Default.MatchCharacter(typeface.FamilyName, Style(font.Bold, font.Italic), null, rune.Value) ?? typeface;
      }
      return typeface;
    }

    public static SKFontStyle Style(bool bold, bool italic) =>
        (bold, italic) switch {
          (true, true) => SKFontStyle.BoldItalic,
          (true, false) => SKFontStyle.Bold,
          (false, true) => SKFontStyle.Italic,
          _ => SKFontStyle.Normal,
        };
  }
}
