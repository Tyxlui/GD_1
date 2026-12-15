using System.Collections.Generic;
using UnityEngine;

public class Placement
{
    public int def;          // номер фигуры 0..11
    public int rot;          // поворот 0..3
    public Vector2Int anchor; // левый нижний угол габарита фигуры на поле
}

public class GeneratedTask
{
    public HashSet<Vector2Int> board = new HashSet<Vector2Int>(); // клетки поля
    public List<Placement> solution = new List<Placement>();      // как фигуры лежат в решении
    public int Width, Height;
}

/// Генерация задачи: фигуры в случайном порядке и с случайным поворотом
/// «приклеиваются» стороной к уже выложенным. Объединение клеток = поле.
/// Решение существует по построению.
public static class LevelGenerator
{
    static readonly Vector2Int[] Dirs = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };

    public static void Shuffle<T>(IList<T> list, System.Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            T tmp = list[i]; list[i] = list[j]; list[j] = tmp;
        }
    }

    public static GeneratedTask Generate(List<int> defs, System.Random rng)
    {
        GeneratedTask best = null;
        float areaLimit = 5f * defs.Count * 1.8f + 2f; // поле не должно быть слишком «растянутым»
        for (int attempt = 0; attempt < 40; attempt++)
        {
            var t = TryGenerate(defs, rng);
            if (t == null) continue;
            if (best == null || t.Width * t.Height < best.Width * best.Height) best = t;
            if (t.Width <= 7 && t.Height <= 7 && t.Width * t.Height <= areaLimit) return t;
        }
        return best;
    }

    static GeneratedTask TryGenerate(List<int> defs, System.Random rng)
    {
        var order = new List<int>(defs);
        Shuffle(order, rng);

        var occupied = new HashSet<Vector2Int>();
        var sol = new List<Placement>();

        foreach (int def in order)
        {
            int rot = rng.Next(4);
            var shape = Pentomino.Get(def, rot);

            if (occupied.Count == 0)
            {
                AddPiece(occupied, sol, def, rot, Vector2Int.zero, shape);
                continue;
            }

            // все положения, где фигура не пересекается и касается стороной выложенных
            var seen = new HashSet<Vector2Int>();
            var cands = new List<KeyValuePair<int, Vector2Int>>(); // (площадь габарита, anchor)
            foreach (var oc in occupied)
            {
                foreach (var d in Dirs)
                {
                    var n = oc + d;
                    if (occupied.Contains(n)) continue;
                    foreach (var s in shape)
                    {
                        var anchor = n - s;
                        if (!seen.Add(anchor)) continue;
                        if (Overlaps(occupied, shape, anchor)) continue;
                        cands.Add(new KeyValuePair<int, Vector2Int>(AreaAfter(occupied, shape, anchor), anchor));
                    }
                }
            }
            if (cands.Count == 0) return null;

            // берём случайное из самых «компактных» положений (иначе получится длинная змейка)
            cands.Sort((a, b) => a.Key.CompareTo(b.Key));
            int pick = rng.Next(Mathf.Max(1, cands.Count / 3));
            AddPiece(occupied, sol, def, rot, cands[pick].Value, shape);
        }

        // сдвигаем всё так, чтобы поле начиналось в (0,0)
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var c in occupied)
        {
            if (c.x < minX) minX = c.x; if (c.y < minY) minY = c.y;
            if (c.x > maxX) maxX = c.x; if (c.y > maxY) maxY = c.y;
        }
        var min = new Vector2Int(minX, minY);
        var task = new GeneratedTask { Width = maxX - minX + 1, Height = maxY - minY + 1 };
        foreach (var c in occupied) task.board.Add(c - min);
        foreach (var p in sol)
            task.solution.Add(new Placement { def = p.def, rot = p.rot, anchor = p.anchor - min });
        return task;
    }

    static void AddPiece(HashSet<Vector2Int> occupied, List<Placement> sol, int def, int rot, Vector2Int anchor, Vector2Int[] shape)
    {
        foreach (var s in shape) occupied.Add(anchor + s);
        sol.Add(new Placement { def = def, rot = rot, anchor = anchor });
    }

    static bool Overlaps(HashSet<Vector2Int> occupied, Vector2Int[] shape, Vector2Int anchor)
    {
        foreach (var s in shape) if (occupied.Contains(anchor + s)) return true;
        return false;
    }

    static int AreaAfter(HashSet<Vector2Int> occupied, Vector2Int[] shape, Vector2Int anchor)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var c in occupied)
        {
            if (c.x < minX) minX = c.x; if (c.y < minY) minY = c.y;
            if (c.x > maxX) maxX = c.x; if (c.y > maxY) maxY = c.y;
        }
        foreach (var s in shape)
        {
            var c = anchor + s;
            if (c.x < minX) minX = c.x; if (c.y < minY) minY = c.y;
            if (c.x > maxX) maxX = c.x; if (c.y > maxY) maxY = c.y;
        }
        return (maxX - minX + 1) * (maxY - minY + 1);
    }
}
