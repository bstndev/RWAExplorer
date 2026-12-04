using Microsoft.Data.Sqlite;

namespace RwaExplorer.Web.Og;

/// <summary>
/// Disk cache of the share images, one PNG per day and drawing version. An image is only a cache: deleting the
/// folder is safe, the next request draws it again from the snapshots.
/// </summary>
public sealed class OgImageStore
{
    /// <summary>Configuration key of the folder; by default, an "og" folder next to the SQLite database.</summary>
    public const string DirectoryKey = "Og:CacheDirectory";

    private readonly string _directory;

    public OgImageStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
    }

    public string Directory
    {
        get { return _directory; }
    }

    public string PathFor(DateOnly day)
    {
        string name = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            + ".v" + OgCardRenderer.Version + ".png";
        return Path.Combine(_directory, name);
    }

    /// <summary>The cached image of <paramref name="day"/>, or null when there is none.</summary>
    public byte[]? TryRead(DateOnly day)
    {
        string path = PathFor(day);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return File.ReadAllBytes(path);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes the image through a temporary file, so a reader never sees half a file. A failure is ignored:
    /// the image is drawn again next time.
    /// </summary>
    public void Save(DateOnly day, byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        string path = PathFor(day);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            System.IO.Directory.CreateDirectory(_directory);
            File.WriteAllBytes(temp, png);
            File.Move(temp, path, overwrite: true);
        }
        catch (IOException)
        {
            TryDelete(temp);
        }
        catch (UnauthorizedAccessException)
        {
            TryDelete(temp);
        }
    }

    /// <summary>The folder for the configured database: "og" next to its file, or a temp folder for an in-memory one.</summary>
    public static string DefaultDirectory(string? connectionString)
    {
        string dataSource = "";
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        }

        if (string.IsNullOrWhiteSpace(dataSource) || dataSource == ":memory:")
        {
            return Path.Combine(Path.GetTempPath(), "rwaexplorer-og");
        }

        string? folder = Path.GetDirectoryName(Path.GetFullPath(dataSource));
        return Path.Combine(folder ?? ".", "og");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
