namespace Felingard.Core.Math;

public interface ISpatialItem
{
    string Id { get; }
    double X { get; }
    double Z { get; }
    double Radius { get; }
}

public readonly record struct ChunkCoord(int Cx, int Cz)
{
    public string Key => $"{Cx},{Cz}";
}

public enum LodTier { High, Medium, Low, Culled }

public sealed class SpatialHashGrid<T> where T : ISpatialItem
{
    public double CellSize { get; }
    private readonly Dictionary<long, List<T>> _cells = new();
    private readonly Dictionary<string, List<long>> _itemCells = new();
    private readonly Dictionary<string, T> _itemsById = new();

    public SpatialHashGrid(double cellSize = 24.0)
    {
        CellSize = System.Math.Max(2.0, cellSize);
    }

    public int Count => _itemsById.Count;

    private static long PackKey(int cx, int cz) => ((long)cx << 32) | (uint)cz;

    public static ChunkCoord WorldToChunk(double x, double z, double chunkSize)
    {
        double safe = System.Math.Max(1.0, chunkSize);
        return new ChunkCoord((int)System.Math.Floor(x / safe), (int)System.Math.Floor(z / safe));
    }

    public static LodTier ResolveLodTier(double x, double z, double focusX, double focusZ, double highMax = 42, double medMax = 86, double lowMax = 155)
    {
        double dx = x - focusX;
        double dz = z - focusZ;
        double dSq = dx * dx + dz * dz;
        if (dSq <= highMax * highMax) return LodTier.High;
        if (dSq <= medMax * medMax) return LodTier.Medium;
        if (dSq <= lowMax * lowMax) return LodTier.Low;
        return LodTier.Culled;
    }

    public void Clear()
    {
        _cells.Clear();
        _itemCells.Clear();
        _itemsById.Clear();
    }

    public void Insert(T item)
    {
        if (_itemsById.ContainsKey(item.Id)) Remove(item.Id);
        double r = System.Math.Max(0, item.Radius);
        int minCx = (int)System.Math.Floor((item.X - r) / CellSize);
        int maxCx = (int)System.Math.Floor((item.X + r) / CellSize);
        int minCz = (int)System.Math.Floor((item.Z - r) / CellSize);
        int maxCz = (int)System.Math.Floor((item.Z + r) / CellSize);

        var keys = new List<long>((maxCx - minCx + 1) * (maxCz - minCz + 1));
        for (int cz = minCz; cz <= maxCz; cz++)
        {
            for (int cx = minCx; cx <= maxCx; cx++)
            {
                long key = PackKey(cx, cz);
                if (!_cells.TryGetValue(key, out var bucket))
                {
                    bucket = new List<T>();
                    _cells[key] = bucket;
                }
                bucket.Add(item);
                keys.Add(key);
            }
        }
        _itemsById[item.Id] = item;
        _itemCells[item.Id] = keys;
    }

    public bool Remove(string id)
    {
        if (!_itemCells.TryGetValue(id, out var keys)) return false;
        foreach (long key in keys)
        {
            if (_cells.TryGetValue(key, out var bucket))
            {
                bucket.RemoveAll(e => e.Id == id);
                if (bucket.Count == 0) _cells.Remove(key);
            }
        }
        _itemCells.Remove(id);
        _itemsById.Remove(id);
        return true;
    }

    public List<T> QueryRadius(double x, double z, double radius)
    {
        double r = System.Math.Max(0, radius);
        int minCx = (int)System.Math.Floor((x - r) / CellSize);
        int maxCx = (int)System.Math.Floor((x + r) / CellSize);
        int minCz = (int)System.Math.Floor((z - r) / CellSize);
        int maxCz = (int)System.Math.Floor((z + r) / CellSize);

        var seen = new HashSet<string>();
        var results = new List<T>();
        for (int cz = minCz; cz <= maxCz; cz++)
        {
            for (int cx = minCx; cx <= maxCx; cx++)
            {
                if (!_cells.TryGetValue(PackKey(cx, cz), out var bucket)) continue;
                foreach (var item in bucket)
                {
                    if (!seen.Add(item.Id)) continue;
                    double dx = item.X - x;
                    double dz = item.Z - z;
                    double maxD = r + System.Math.Max(0, item.Radius);
                    if (dx * dx + dz * dz <= maxD * maxD) results.Add(item);
                }
            }
        }
        return results;
    }
}
