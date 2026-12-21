using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Soenneker.Enumerables.CommaSeparated;

namespace Soenneker.Extensions.Type;

internal static class CollectionParsers
{
    internal static readonly FrozenDictionary<System.Type, Func<ReadOnlySpan<char>, object?>> Parsers = CreateCollectionParsers();

    private static FrozenDictionary<System.Type, Func<ReadOnlySpan<char>, object?>> CreateCollectionParsers()
    {
        var parsers = new Dictionary<System.Type, Func<ReadOnlySpan<char>, object?>>();

        // These types have the same invariant ISpanParsable defaults as the scalar parsers.
        Register<int>();
        Register<long>();
        Register<short>();
        Register<ushort>();
        Register<uint>();
        Register<ulong>();
        Register<byte>();
        Register<sbyte>();
        Register<float>();
        Register<double>();
        Register<decimal>();
        Register<bool>();
        Register<Guid>();
        Register<TimeSpan>();
        Register<DateOnly>();
        Register<TimeOnly>();
        return parsers.ToFrozenDictionary();

        void Register<T>() where T : struct, ISpanParsable<T>
        {
            parsers.Add(typeof(T[]), static value => ParseCollection<T>(value, false));
            parsers.Add(typeof(List<T>), static value => ParseCollection<T>(value, true));
        }
    }

    private static object? ParseCollection<T>(ReadOnlySpan<char> value, bool asList) where T : struct, ISpanParsable<T>
    {
        // The caller already trimmed the input. Parse a single value before allocating storage.
        if (!value.Contains(','))
        {
            if (value.IsEmpty)
                return asList ? new List<T>() : Array.Empty<T>();

            if (!T.TryParse(value, CultureInfo.InvariantCulture, out T item))
                return null;

            return asList ? new List<T>(1) { item } : new[] { item };
        }

        var csv = new CommaSeparatedEnumerable(value);
        int count = csv.Count();
        object result;
        Span<T> items;
        if (asList)
        {
            var list = new List<T>(count);
            CollectionsMarshal.SetCount(list, count);
            items = CollectionsMarshal.AsSpan(list);
            result = list;
        }
        else
        {
            var array = new T[count];
            items = array;
            result = array;
        }

        int index = 0;
        foreach (ReadOnlySpan<char> token in csv)
        {
            if (!T.TryParse(token, CultureInfo.InvariantCulture, out T parsed))
                return null;
            items[index++] = parsed;
        }

        return result;
    }
}
