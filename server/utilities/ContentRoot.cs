#nullable enable
using System;
using System.IO;
using System.Linq;

namespace Maps.Utilities {
  /// <summary>Finds the site's data files. Paths are written "~/res/...".</summary>
  internal static class ContentRoot {
    // The build output directory sits below the content root in development and in tests.
    private static readonly string s_contentRoot = FindContentRoot();

    private static string FindContentRoot() {
      // Check for res/styles/ which only exists in the real project root,
      // not in the partial res/ copy the Web SDK places in output directories.
      string dir = AppContext.BaseDirectory;
      while (!string.IsNullOrEmpty(dir)) {
        if (Directory.Exists(Path.Combine(dir, "res", "styles")))
          return dir;
        string? parent = Path.GetDirectoryName(dir);
        if (parent == dir) break;
        dir = parent!;
      }
      throw new InvalidOperationException(
          $"Cannot locate content root (searching for 'res/styles/' from '{AppContext.BaseDirectory}')");
    }

    public static string FullPath => s_contentRoot;

    public static string MapPath(string virtualPath) {
      if (virtualPath.StartsWith("~/", StringComparison.Ordinal))
        virtualPath = virtualPath[2..];

      // Resolve path components case-insensitively (Linux filesystem is case-sensitive;
      // the sector data was authored on Windows where filenames are case-insensitive).
      var parts = virtualPath.TrimStart('/').Split('/');
      string current = s_contentRoot;
      foreach (var part in parts) {
        string exact = Path.Combine(current, part);
        if (File.Exists(exact) || Directory.Exists(exact)) {
          current = exact;
        } else {
          // Case-insensitive fallback
          string? match = null;
          try {
            match = Directory.GetFileSystemEntries(current)
                .FirstOrDefault(e => string.Equals(
                    Path.GetFileName(e), part,
                    StringComparison.OrdinalIgnoreCase));
          } catch { }
          current = match ?? exact; // use best-effort path even if missing
        }
      }
      return current;
    }
  }
}
