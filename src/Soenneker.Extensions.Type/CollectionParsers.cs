using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Soenneker.Enumerables.CommaSeparated;

namespace Soenneker.Extensions.Type;

internal static class CollectionParsers
{
    internal static readonly FrozenDictionary<System.Type, Func<ReadOnlySpan<char>, object?>> Parsers = CreateCollectionParsers();

    private static FrozenDictionary<System.Type, Func<ReadOnlySpan<char>, object?>> CreateCollectionParsers()
    {
        var parsers = new Dictionary<System.Type, Func<ReadOnlySpan<char>, object?>>(78);

        // Register arrays and lists for both T and Nullable<T>.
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
        Register<char>();
        Register<DateTime>();
        Register<DateTimeOffset>();
        parsers.Add(typeof(string[]), static value => ParseStrings(value, false));
        parsers.Add(typeof(List<string>), static value => ParseStrings(value, true));
        return parsers.ToFrozenDictionary();

        void Register<T>() where T : struct, ISpanParsable<T>
        {
            parsers.Add(typeof(T[]), static value => ParseCollection<T>(value, false));
            parsers.Add(typeof(List<T>), static value => ParseCollection<T>(value, true));
            parsers.Add(typeof(T?[]), static value => ParseNullableCollection<T>(value, false));
            parsers.Add(typeof(List<T?>), static value => ParseNullableCollection<T>(value, true));
        }
    }

    private static object? ParseCollection<T>(ReadOnlySpan<char> value, bool asList) where T : struct, ISpanParsable<T>
    {
        // The caller already trimmed the input. Parse a single value before allocating storage.
        if (!value.Contains(','))
        {
            if (value.IsEmpty)
                return asList ? new List<T>() : Array.Empty<T>();

            if (!TryReadValue(value, out T item))
                return null;

            return asList ? new List<T>(1) { item } : new[] { item };
        }

        if (value.Length > 256)
            return ParseLargeCollection<T>(value, asList);

        Span<Range> ranges = stackalloc Range[32];
        int count = value.Split(ranges, ',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        // A full destination can include an unsplit remainder in the final range.
        if (count < ranges.Length)
        {
            object result = Allocate(count, asList, out Span<T> items);
            for (int i = 0; i < count; i++)
            {
                if (!TryReadValue(value[ranges[i]], out T parsed))
                    return null;
                items[i] = parsed;
            }

            return result;
        }

        return ParseLargeCollection<T>(value, asList);
    }

    private static object? ParseLargeCollection<T>(ReadOnlySpan<char> value, bool asList) where T : struct, ISpanParsable<T>
    {
        var csv = new CommaSeparatedEnumerable(value);
        object result = Allocate(csv.Count(), asList, out Span<T> items);
        int index = 0;
        foreach (ReadOnlySpan<char> token in csv)
        {
            if (!TryReadValue(token, out T parsed))
                return null;
            items[index++] = parsed;
        }

        return result;
    }

    private static object? ParseNullableCollection<T>(ReadOnlySpan<char> value, bool asList) where T : struct, ISpanParsable<T>
    {
        if (!value.Contains(','))
        {
            if (value.IsEmpty)
                return asList ? new List<T?>() : Array.Empty<T?>();

            if (!TryReadValue(value, out T item))
                return null;

            return asList ? new List<T?>(1) { item } : new T?[] { item };
        }

        // Empty tokens are skipped by the CSV enumerator, including for nullable elements.
        var csv = new CommaSeparatedEnumerable(value);
        object result = Allocate(csv.Count(), asList, out Span<T?> items);
        int index = 0;
        foreach (ReadOnlySpan<char> token in csv)
        {
            if (!TryReadValue(token, out T parsed))
                return null;
            items[index++] = parsed;
        }

        return result;
    }

    internal static object ParseStrings(ReadOnlySpan<char> value, bool asList)
    {
        var csv = new CommaSeparatedEnumerable(value);
        object result = Allocate(csv.Count(), asList, out Span<string> items);
        int index = 0;
        foreach (ReadOnlySpan<char> token in csv)
            items[index++] = token.ToString();

        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object Allocate<T>(int count, bool asList, out Span<T> items)
    {
        if (asList)
        {
            var list = new List<T>(count);
            CollectionsMarshal.SetCount(list, count);
            items = CollectionsMarshal.AsSpan(list);
            return list;
        }

        var array = new T[count];
        items = array;
        return array;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadValue<T>(ReadOnlySpan<char> token, out T value) where T : struct, ISpanParsable<T>
    {
        if (typeof(T) == typeof(DateTime))
        {
            bool success = DateTime.TryParse(token, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime time);
            value = (T)(object)time;
            return success;
        }

        if (typeof(T) == typeof(DateTimeOffset))
        {
            bool success = DateTimeOffset.TryParse(token, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset time);
            value = (T)(object)time;
            return success;
        }

        return T.TryParse(token, CultureInfo.InvariantCulture, out value);
    }
}
