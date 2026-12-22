using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Soenneker.Extensions.Type.Tests;

public class TypeExtensionTests
{
    [Test]
    public async System.Threading.Tasks.ValueTask Single_collection_values_preserve_trimming_nullability_and_invalid_input()
    {
        var names = (string[])typeof(string[]).ConvertPropertyValue("  only  ")!;
        var empty = (List<string>)typeof(List<string>).ConvertPropertyValue("  ")!;
        var numbers = (List<int?>)typeof(List<int?>).ConvertPropertyValue(" 42 ")!;

        await Assert.That(names.Single()).IsEqualTo("only");
        await Assert.That(empty.Count).IsEqualTo(0);
        await Assert.That(numbers.Single()).IsEqualTo((int?)42);
        await Assert.That(typeof(int?[]).ConvertPropertyValue("invalid")).IsNull();
    }

    [Test]
    public async System.Threading.Tasks.ValueTask ConvertPropertyValue_Array_PreservesElementTypeAndValues(CancellationToken cancellationToken)
    {
        var result = (int[])typeof(int[]).ConvertPropertyValue("1,2,3")!;

        await Assert.That(result.Length).IsEqualTo(3);
        await Assert.That(result[0]).IsEqualTo(1);
        await Assert.That(result[2]).IsEqualTo(3);
    }

    [Test]
    public async System.Threading.Tasks.ValueTask ConvertPropertyValue_InvalidArrayElement_ReturnsNull(CancellationToken cancellationToken)
    {
        object? result = typeof(int[]).ConvertPropertyValue("1,invalid,3");

        await Assert.That(result).IsNull();
    }

    [Test]
    public async System.Threading.Tasks.ValueTask NullableCollection_SkipsEmptyTokensAndRejectsInvalidValues()
    {
        var result = (List<int?>)typeof(List<int?>).ConvertPropertyValue(" , 1, ,2,, 3,")!;
        await Assert.That(result.SequenceEqual(new int?[] { 1, 2, 3 })).IsTrue();
        await Assert.That(typeof(long?[]).ConvertPropertyValue("1,bad,2")).IsNull();
    }

    [Test]
    public async System.Threading.Tasks.ValueTask DateCollection_PreservesKindAndOffset()
    {
        var dates = (DateTime[])typeof(DateTime[]).ConvertPropertyValue("2025-01-01T03:00:00Z,2025-01-02")!;
        var offsets = (List<DateTimeOffset?>)typeof(List<DateTimeOffset?>).ConvertPropertyValue("2025-01-01T03:00:00+02:00")!;
        await Assert.That(dates[0].Kind).IsEqualTo(DateTimeKind.Utc);
        await Assert.That(dates[1].Kind).IsEqualTo(DateTimeKind.Unspecified);
        await Assert.That(offsets[0]!.Value.Offset).IsEqualTo(TimeSpan.FromHours(2));
    }

    [Test]
    public async System.Threading.Tasks.ValueTask Collection_HandlesRangeBufferBoundaries()
    {
        foreach (int size in new[] { 31, 32, 33, 300 })
        {
            int[] expected = Enumerable.Range(0, size).ToArray();
            string input = string.Join(", ", expected);
            var result = (int[])typeof(int[]).ConvertPropertyValue(input)!;
            await Assert.That(result.SequenceEqual(expected)).IsTrue();
        }
    }

    [Test]
    public async System.Threading.Tasks.ValueTask TextCollections_TrimAndSkipBlankTokens()
    {
        var words = (string[])typeof(string[]).ConvertPropertyValue(" a,  ,bc ,")!;
        await Assert.That(words.SequenceEqual(new[] { "a", "bc" })).IsTrue();
        await Assert.That(typeof(char[]).ConvertPropertyValue("a, bc")).IsNull();
    }
}
