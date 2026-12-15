using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// 12 фигур пентамино. Игрок может ТОЛЬКО поворачивать (на 90°), зеркалить нельзя,
/// поэтому и генератор использует только 4 поворота (без отражений).
public static class Pentomino
{
    public const int Count = 12;
    public const int IdxN = 3;
    public const int IdxX = 9;

    public static readonly string[] Names = { "F", "I", "L", "N", "P", "T", "U", "V", "W", "X", "Y", "Z" };

    // Рисунки фигур, строки сверху вниз ('#' = клетка)
    static readonly string[][] Art =
    {
        new[] { ".##", "##.", ".#." },        // F
        new[] { "#####" },                    // I
        new[] { "#.", "#.", "#.", "##" },     // L
        new[] { ".#", ".#", "##", "#." },     // N
        new[] { "##", "##", "#." },           // P
        new[] { "###", ".#.", ".#." },        // T
        new[] { "#.#", "###" },               // U
        new[] { "#..", "#..", "###" },        // V
        new[] { "#..", "##.", ".##" },        // W
        new[] { ".#.", "###", ".#." },        // X
        new[] { ".#", "##", ".#", ".#" },     // Y
        new[] { "##.", ".#.", ".##" },        // Z
    };

    // [фигура][поворот] -> клетки, сдвинутые так, что min x = min y = 0
    static readonly Vector2Int[][][] rotations = new Vector2Int[Count][][];

    static Pentomino()
    {
        for (int d = 0; d < Count; d++)
        {
            var cells = Parse(Art[d]);
            rotations[d] = new Vector2Int[4][];
            for (int r = 0; r < 4; r++)
            {
                rotations[d][r] = Normalize(cells);
                cells = RotateCW(cells);
            }
        }
    }

    public static Vector2Int[] Get(int def, int rot)
    {
        return rotations[def][((rot % 4) + 4) % 4];
    }

    public static Vector2Int Size(Vector2Int[] cells)
    {
        int w = 0, h = 0;
        foreach (var c in cells) { if (c.x + 1 > w) w = c.x + 1; if (c.y + 1 > h) h = c.y + 1; }
        return new Vector2Int(w, h);
    }

    /// Совпадают ли формы двух поворотов (у X, I, Z и т.д. часть поворотов одинакова).
    public static bool SameShape(int def, int rotA, int rotB)
    {
        return Key(Get(def, rotA)) == Key(Get(def, rotB));
    }

    static string Key(Vector2Int[] cells)
    {
        var l = new List<Vector2Int>(cells);
        l.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
        var sb = new StringBuilder();
        foreach (var c in l) sb.Append(c.x).Append(',').Append(c.y).Append(';');
        return sb.ToString();
    }

    static Vector2Int[] Parse(string[] rows)
    {
        var list = new List<Vector2Int>();
        for (int r = 0; r < rows.Length; r++)
            for (int c = 0; c < rows[r].Length; c++)
                if (rows[r][c] == '#') list.Add(new Vector2Int(c, rows.Length - 1 - r));
        return list.ToArray();
    }

    static Vector2Int[] RotateCW(Vector2Int[] cells)
    {
        var res = new Vector2Int[cells.Length];
        for (int i = 0; i < cells.Length; i++) res[i] = new Vector2Int(cells[i].y, -cells[i].x);
        return res;
    }

    static Vector2Int[] Normalize(Vector2Int[] cells)
    {
        int minX = int.MaxValue, minY = int.MaxValue;
        foreach (var c in cells) { if (c.x < minX) minX = c.x; if (c.y < minY) minY = c.y; }
        var res = new Vector2Int[cells.Length];
        for (int i = 0; i < cells.Length; i++) res[i] = new Vector2Int(cells[i].x - minX, cells[i].y - minY);
        return res;
    }
}
