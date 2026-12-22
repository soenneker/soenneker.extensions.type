using System.Diagnostics.CodeAnalysis;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Text.Json.Serialization;
using Soenneker.Enumerables.CommaSeparated;

namespace Soenneker.Extensions.Type;

/// <summary>
/// Represents the type extension.
/// </summary>
public static class TypeExtension
{
    private static int _jsonNameCount;
    private const int _jsonNameCacheCapacity = 1024;
    private static readonly FrozenDictionary<System.Type, Func<ReadOnlySpan<char>, object?>> _parsers =
        new Dictionary<System.Type, Func<ReadOnlySpan<char>, object?>>
        {
            [typeof(string)] = static s => s.ToString(),

            [typeof(int)] = static s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null,
            [typeof(long)] = static s => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : null,
            [typeof(short)] = static s => short.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out short v) ? v : null,
            [typeof(ushort)] = static s => ushort.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort v) ? v : null,
            [typeof(uint)] = static s => uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) ? v : null,
            [typeof(ulong)] = static s => ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong v) ? v : null,
            [typeof(byte)] = static s => byte.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte v) ? v : null,
            [typeof(sbyte)] = static s => sbyte.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out sbyte v) ? v : null,

            [typeof(float)] = static s =>
                float.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out float v) ? v : null,
            [typeof(double)] = static s => double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double v)
                ? v
                : null,
            [typeof(decimal)] = static s => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal v) ? v : null,

            [typeof(bool)] = static s => bool.TryParse(s, out bool v) ? v : null,

            [typeof(DateTime)] = static s => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime v) ? v : null,
            [typeof(DateTimeOffset)] = static s =>
                DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset v) ? v : null,

            [typeof(TimeSpan)] = static s => TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out TimeSpan v) ? v : null,
            [typeof(Guid)] = static s => Guid.TryParse(s, out Guid v) ? v : null,

            [typeof(Uri)] = static s =>
            {
                // unavoidable string allocation
                var str = s.ToString();
                return Uri.TryCreate(str, UriKind.RelativeOrAbsolute, out Uri? uri) ? uri : null;
            },

            [typeof(char)] = static s => s.Length == 1 ? s[0] : null,

            [typeof(DateOnly)] = static s => DateOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly v) ? v : null,
            [typeof(TimeOnly)] = static s => TimeOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly v) ? v : null,
        }.ToFrozenDictionary();

    private static readonly ConcurrentDictionary<(System.Type, string), string> _jsonNameCache = new();

    private static readonly ConcurrentDictionary<System.Type, (System.Type Element, Func<int, IList> Factory)> _listFactoryCache = new();

    /// <summary>
    /// Reads public static fields assignable to the requested type and returns their values.
    /// </summary>
    /// <typeparam name="TFieldType">The required static-field value type.</typeparam>
    /// <param name="type">The reflected type to inspect.</param>
    /// <returns>Values of matching public static fields.</returns>
    [Pure]
    public static List<TFieldType> GetFieldsOfType<TFieldType>([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields)] this System.Type type)
    {
        FieldInfo[] fields = type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        var result = new List<TFieldType>(fields.Length);
        System.Type target = typeof(TFieldType);

        foreach (FieldInfo field in fields)
        {
            if (target.IsAssignableFrom(field.FieldType))
                result.Add((TFieldType)field.GetValue(null)!);
        }

        return result;
    }

    /// <summary>
    /// Returns implemented interfaces for a class, or the interface itself followed by its inherited interfaces.
    /// </summary>
    /// <param name="type">The reflected type to inspect.</param>
    /// <returns>The relevant interfaces in reflection order.</returns>
    [Pure]
    public static IEnumerable<System.Type> GetInterfacesAndSelf([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] this System.Type type)
    {
        if (type is null)
            throw new ArgumentNullException(nameof(type));

        if (!type.IsInterface)
            return type.GetInterfaces();

        System.Type[] interfaces = type.GetInterfaces();
        var result = new System.Type[interfaces.Length + 1];
        result[0] = type;
        Array.Copy(interfaces, 0, result, 1, interfaces.Length);
        return result;
    }

    /// <summary>
    /// Determines whether a type has a built-in numeric <see cref="TypeCode"/>.
    /// </summary>
    /// <param name="type">The reflected type to inspect.</param>
    /// <returns>True for a built-in numeric type.</returns>
    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsNumeric(this System.Type type)
    {
        var typeCode = (int)System.Type.GetTypeCode(type);
        return typeCode is > 4 and < 16;
    }

    /// <summary>
    /// Returns a property's <see cref="System.Text.Json.Serialization.JsonPropertyNameAttribute"/> name, falling back to the CLR property name.
    /// </summary>
    /// <param name="type">The reflected type to inspect.</param>
    /// <param name="propertyName">The CLR property name.</param>
    /// <returns>The JSON property name.</returns>
    [Pure]
    public static string GetJsonPropertyName([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] this System.Type type, string propertyName)
    {
        if (type is null)
            throw new ArgumentNullException(nameof(type));

        if (propertyName is null)
            throw new ArgumentNullException(nameof(propertyName));

        var key = (type, propertyName);
        if (_jsonNameCache.TryGetValue(key, out string? cached))
            return cached;

        PropertyInfo? property = type.GetProperty(propertyName);
        string name = property?.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? propertyName;

        // Only cache real properties. Arbitrary miss strings must not permanently grow the cache.
        if (property is not null && Volatile.Read(ref _jsonNameCount) < _jsonNameCacheCapacity && _jsonNameCache.TryAdd(key, name))
            Interlocked.Increment(ref _jsonNameCount);

        return name;
    }

    /// <summary>
    /// Converts text to a value compatible with a target property type, including nullable and enum types.
    /// </summary>
    /// <param name="targetType">The type the returned value must satisfy.</param>
    /// <param name="value">The textual property value to convert.</param>
    /// <returns>The converted value; nullable targets may produce null.</returns>
    [Pure]
    [RequiresDynamicCode("Converting arbitrary collection types can require runtime generic instantiations.")]
    public static object? ConvertPropertyValue(this System.Type targetType, string value)
    {
        if (targetType == typeof(string))
            return value?.Trim() ?? string.Empty;

        if (targetType == typeof(Uri))
            return Uri.TryCreate(value?.Trim() ?? string.Empty, UriKind.RelativeOrAbsolute, out Uri? uri) ? uri : null;

        // Keep the original string when the collection has one already-trimmed element.
        if (targetType == typeof(string[]) || targetType == typeof(List<string>))
        {
            if (value.AsSpan().Contains(','))
                return CollectionParsers.ParseStrings(value.AsSpan().Trim(), targetType == typeof(List<string>));

            string item = value?.Trim() ?? string.Empty;
            if (targetType == typeof(string[]))
                return item.Length == 0 ? Array.Empty<string>() : new[] { item };

            return item.Length == 0 ? new List<string>() : new List<string>(1) { item };
        }

        return ConvertPropertyValueCore(targetType, value.AsSpan());
    }

    [Pure]
    [RequiresDynamicCode("Converting arbitrary collection types can require runtime generic instantiations.")]
    private static object? ConvertPropertyValueCore(System.Type? targetType, ReadOnlySpan<char> value)
    {
        if (targetType is null)
            return null;

        value = value.Trim();

        if ((targetType.IsArray || targetType.IsGenericType) && CollectionParsers.Parsers.TryGetValue(targetType, out var parseCollection))
            return parseCollection(value);

        // Nullable<T>
        if (targetType.IsGenericType && Nullable.GetUnderlyingType(targetType) is { } underlying)
        {
            if (value.IsEmpty)
                return null;

            targetType = underlying;
        }

        // --------------------------------------------------------
        // Array
        // --------------------------------------------------------
        if (targetType.IsArray)
        {
            System.Type? elementType = targetType.GetElementType();
            if (elementType is null)
                return null;

            var csv = new CommaSeparatedEnumerable(value);

            int count = csv.Count();
            var array = Array.CreateInstanceFromArrayType(targetType, count);

            var i = 0;
            foreach (ReadOnlySpan<char> token in csv)
            {
                object? converted = ConvertPropertyValueCore(elementType, token);
                if (converted is null && !IsAllowedNull(elementType, token))
                    return null;

                array.SetValue(converted, i++);
            }

            return array;
        }

        // --------------------------------------------------------
        // List<T>
        // --------------------------------------------------------
        if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(List<>))
        {
            var (elementType, factory) = _listFactoryCache.GetOrAdd(targetType,
                static listType =>
                {
                    System.Type element = listType.GetGenericArguments()[0];
                    return (element, CreateListFactory(element));
                });

            var csv = new CommaSeparatedEnumerable(value);
            int count = csv.Count();

            IList list = factory(count);

            foreach (ReadOnlySpan<char> token in csv)
            {
                object? converted = ConvertPropertyValueCore(elementType, token);
                if (converted is null && !IsAllowedNull(elementType, token))
                    return null;

                list.Add(converted);
            }

            return list;
        }

        // --------------------------------------------------------
        // Enum
        // --------------------------------------------------------
        if (targetType.IsEnum)
        {
            return Enum.TryParse(targetType, value, ignoreCase: true, out object? e) ? e : null;
        }

        // --------------------------------------------------------
        // Fast primitives
        // --------------------------------------------------------
        if (_parsers.TryGetValue(targetType, out Func<ReadOnlySpan<char>, object?>? parser))
            return parser(value);

        return null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsAllowedNull(System.Type type, ReadOnlySpan<char> value)
    {
        return Nullable.GetUnderlyingType(type) is not null && value.Trim().IsEmpty;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    [RequiresDynamicCode("Converting arbitrary collection types can require runtime generic instantiations.")]
    private static Func<int, IList> CreateListFactory(System.Type elementType)
    {
        System.Type listType = typeof(List<>).MakeGenericType(elementType);

        // Prefer List<T>(int capacity)
        ConstructorInfo? capCtor = listType.GetConstructor([typeof(int)]);
        if (capCtor is not null)
            return CompileCapacityCtor(capCtor);

        // Fallback: parameterless
        ConstructorInfo? ctor = listType.GetConstructor(System.Type.EmptyTypes);
        if (ctor is null)
            throw new InvalidOperationException($"Could not find a usable constructor for {listType}.");

        return CompileParameterlessCtor(ctor);
    }

    private static Func<int, IList> CompileCapacityCtor(ConstructorInfo ctor)
    {
        // (int cap) => (IList)new List<T>(cap)
        ParameterExpression cap = Expression.Parameter(typeof(int), "cap");
        NewExpression @new = Expression.New(ctor, cap);
        UnaryExpression cast = Expression.Convert(@new, typeof(IList));
        return Expression.Lambda<Func<int, IList>>(cast, cap)
                         .Compile();
    }

    private static Func<int, IList> CompileParameterlessCtor(ConstructorInfo ctor)
    {
        // (_cap) => (IList)new List<T>()
        ParameterExpression cap = Expression.Parameter(typeof(int), "cap");
        NewExpression @new = Expression.New(ctor);
        UnaryExpression cast = Expression.Convert(@new, typeof(IList));
        return Expression.Lambda<Func<int, IList>>(cast, cap)
                         .Compile();
    }
}
