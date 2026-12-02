using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using MT3CardTools.Src.CardTools.Objects;

namespace MT3CardTools.Src.CardTools
{
    /// <summary>Field-by-field comparison of two cards (decoded Data1 / Data2 objects).</summary>
    public static class CardDiff
    {
        public static List<string> Compare(Card a, Card b)
        {
            var diffs = new List<string>();
            if (a.Version != b.Version)
                diffs.Add($"Version: {a.Version} -> {b.Version}");
            var fa = Card.GetFamily(a.Version);
            var fb = Card.GetFamily(b.Version);
            if (fa != fb)
            {
                diffs.Add("Cards use different data layouts, field comparison skipped.");
                return diffs;
            }
            switch (fa)
            {
                case Card.ECardFamily.V337:
                    CompareCards(a.GetObject<Card_v337>(), b.GetObject<Card_v337>(), diffs);
                    break;
                case Card.ECardFamily.V363:
                    CompareCards(a.GetObject<Card_v363>(), b.GetObject<Card_v363>(), diffs);
                    break;
                case Card.ECardFamily.V386:
                    CompareCards(a.GetObject<Card_v386>(), b.GetObject<Card_v386>(), diffs);
                    break;
                default:
                    diffs.Add("Unsupported card version, field comparison skipped.");
                    break;
            }
            return diffs;
        }

        static void CompareCards(object x, object y, List<string> diffs)
        {
            foreach (var name in new[] { "Data_1", "Data_2" })
            {
                var prop = x.GetType().GetProperty(name);
                if (prop == null)
                    continue;
                CompareValues(name, prop.GetValue(x), prop.GetValue(y), diffs);
            }
        }

        static bool IsLeaf(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal);

        static void CompareValues(string path, object x, object y, List<string> diffs)
        {
            if (x == null || y == null)
            {
                if (x != y)
                    diffs.Add($"{path}: {x ?? "null"} -> {y ?? "null"}");
                return;
            }
            var t = x.GetType();
            if (x is byte[] bx && y is byte[] by)
            {
                if (!bx.SequenceEqual(by))
                    diffs.Add($"{path}: {BitConverter.ToString(bx)} -> {BitConverter.ToString(by)}");
                return;
            }
            if (IsLeaf(t))
            {
                if (!x.Equals(y))
                    diffs.Add($"{path}: {x} -> {y}");
                return;
            }
            if (x is IEnumerable ex && y is IEnumerable ey)
            {
                var lx = ex.Cast<object>().ToList();
                var ly = ey.Cast<object>().ToList();
                if (lx.Count != ly.Count)
                    diffs.Add($"{path}.Count: {lx.Count} -> {ly.Count}");
                for (int i = 0; i < Math.Min(lx.Count, ly.Count); i++)
                    CompareValues($"{path}[{i}]", lx[i], ly[i], diffs);
                return;
            }
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length > 0 || !p.CanRead)
                    continue;
                CompareValues($"{path}.{p.Name}", p.GetValue(x), p.GetValue(y), diffs);
            }
        }
    }
}
