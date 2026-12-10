using System.Buffers.Binary;
using DisVM;

namespace DisVM.Tests;

// docs/ADDRESSES.md A1/A5: the token table's own contract, independent of the
// interpreter: ranges, stability, reissue and the exhaustion fault.
public class AddressTableTests
{
    [Fact]
    public void Constants_keep_tokens_between_heap_and_frame_handles()
    {
        Assert.Equal(0x10000000, AddressTable.Start);
        Assert.Equal(0x20000000, AddressTable.Limit);

        var table = new AddressTable();
        Assert.Equal(AddressTable.Start, table.FirstToken);
        Assert.Equal(AddressTable.Limit, table.TokenLimit);
        Assert.Equal(AddressTable.Limit - AddressTable.Start, table.SlotCount);
        Assert.Equal(0, table.Count);
        Assert.Equal(0, table.FreeCount);
        Assert.Equal(0, table.NextSlot);
        Assert.Empty(table.Tokens);
    }

    [Fact]
    public void A_lea_with_no_buffer_is_a_fault_not_a_token()
    {
        var table = new AddressTable();
        var ex = Assert.Throws<DisRuntimeException>(() => table.Add(null, 0));
        Assert.Contains("LEA of an invalid address", ex.Message, StringComparison.Ordinal);
        Assert.Equal(0, table.Count);
    }

    [Fact]
    public void Each_value_resolves_to_the_storage_it_was_created_for()
    {
        var table = new AddressTable();
        var first = new byte[8];
        var second = new byte[8];

        int a = table.Add(first, 3);
        int b = table.Add(second, 5);

        Assert.NotEqual(a, b);
        Assert.Equal(AddressTable.Start, a);
        Assert.Equal(AddressTable.Start + 1, b);
        Assert.Equal(2, table.NextSlot);
        Assert.Equal(2, table.Count);
        Assert.True(table.TryResolve(a, out var bufferA, out int offsetA));
        Assert.Same(first, bufferA);
        Assert.Equal(3, offsetA);
        Assert.True(table.TryResolve(b, out var bufferB, out int offsetB));
        Assert.Same(second, bufferB);
        Assert.Equal(5, offsetB);
        Assert.False(table.TryResolve(a + 1000, out _, out _));
    }

    [Fact]
    public void A_value_proved_unreachable_is_reissued_to_the_next_entry()
    {
        var table = new AddressTable();
        var dropped = new byte[8];
        var kept = new byte[8];
        var fresh = new byte[8];

        int gone = table.Add(dropped, 1);
        int live = table.Add(kept, 2);

        Assert.Equal(1, table.Sweep(new HashSet<int> { live, live + 1000 }));
        Assert.Equal(1, table.Count);
        Assert.Equal(1, table.FreeCount);
        Assert.False(table.TryResolve(gone, out _, out _));
        Assert.True(table.TryResolve(live, out _, out _));

        int reused = table.Add(fresh, 9);
        Assert.Equal(gone, reused); // its old reference was proved unreachable
        Assert.Equal(0, table.FreeCount);
        Assert.True(table.TryResolve(reused, out var buffer, out int offset));
        Assert.Same(fresh, buffer);
        Assert.Equal(9, offset);
    }

    [Fact]
    public void A_sweep_with_nothing_dead_keeps_every_entry()
    {
        var table = new AddressTable();
        int token = table.Add(new byte[1], 0);

        Assert.Equal(0, table.Sweep(new HashSet<int> { token }));
        Assert.Equal(1, table.Count);
        Assert.Equal(0, table.FreeCount);
        Assert.True(table.TryResolve(token, out _, out _));
        Assert.Throws<ArgumentNullException>(() => table.Sweep(null!));
    }

    [Fact]
    public void A_full_range_faults_without_leaving_it()
    {
        var table = new AddressTable();
        table.SetRange(AddressTable.Start, AddressTable.Start + 2);
        Assert.Equal(2, table.SlotCount);

        Assert.Equal(AddressTable.Start, table.Add(new byte[1], 0));
        Assert.Equal(AddressTable.Start + 1, table.Add(new byte[1], 0));
        Assert.Equal(2, table.NextSlot);

        var ex = Assert.Throws<DisRuntimeException>(() => table.Add(new byte[1], 0));
        Assert.Contains("address table exhausted", ex.Message, StringComparison.Ordinal);
        Assert.Equal(2, table.Count);
        Assert.Equal(2, table.NextSlot);
        Assert.All(table.Tokens, t => Assert.InRange(t, AddressTable.Start, AddressTable.Start + 1));
    }

    [Fact]
    public void A_range_outside_the_token_space_is_rejected()
    {
        var table = new AddressTable();
        Assert.Throws<ArgumentOutOfRangeException>(
            () => table.SetRange(AddressTable.Start - 1, AddressTable.Start + 16));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => table.SetRange(AddressTable.Start, AddressTable.Limit + 1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => table.SetRange(AddressTable.Start + 16, AddressTable.Start + 16));

        table.Add(new byte[1], 0);
        var ex = Assert.Throws<InvalidOperationException>(
            () => table.SetRange(AddressTable.Start, AddressTable.Start + 16));
        Assert.Contains("cannot change while entries exist", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_whole_range_is_a_valid_narrowing()
    {
        var table = new AddressTable();
        table.SetRange(AddressTable.Start, AddressTable.Limit);
        Assert.Equal(AddressTable.Limit - AddressTable.Start, table.SlotCount);
        Assert.Equal(AddressTable.Start, table.FirstToken);
        Assert.Equal(AddressTable.Limit, table.TokenLimit);
    }

    [Fact]
    public void Narrowing_the_range_drops_values_from_the_old_free_list()
    {
        var table = new AddressTable();
        table.SetRange(AddressTable.Start + 8, AddressTable.Start + 16);
        int old = table.Add(new byte[1], 0);
        Assert.Equal(AddressTable.Start + 8, old);
        table.Sweep(new HashSet<int>());
        Assert.Equal(1, table.FreeCount);

        table.SetRange(AddressTable.Start, AddressTable.Start + 2);

        Assert.Equal(0, table.FreeCount);
        Assert.Equal(AddressTable.Start, table.Add(new byte[1], 0));
    }

    [Fact]
    public void Reset_drops_entries_and_issues_from_the_first_value_again()
    {
        var table = new AddressTable();
        int first = table.Add(new byte[1], 0);
        table.Add(new byte[1], 0);
        table.Sweep(new HashSet<int>());

        table.Reset();

        Assert.Equal(0, table.Count);
        Assert.Equal(0, table.FreeCount);
        Assert.Equal(0, table.NextSlot);
        Assert.Empty(table.Tokens);
        Assert.Equal(first, table.Add(new byte[1], 0));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public void Gather_words_keeps_only_values_in_the_token_range(int wordBytes)
    {
        var data = Words(wordBytes, AddressTable.Start, AddressTable.Limit,
            AddressTable.Start - 1, AddressTable.Limit - 1, 0, -1);

        var live = new HashSet<int>();
        AddressTable.GatherWords(data, 0, data.Length, wordBytes, live);

        Assert.Equal(new[] { AddressTable.Start, AddressTable.Limit - 1 }, live.OrderBy(v => v));
    }

    [Fact]
    public void Gather_words_honours_the_offset_and_length_window()
    {
        var data = Words(4, 0, AddressTable.Start, 0, AddressTable.Start + 1);

        Assert.Equal(new[] { AddressTable.Start }, Gather(data, 4, 4, 4));
        Assert.Empty(Gather(data, 0, 4, 4));
        Assert.Empty(Gather(data, 4, 3, 4));   // no complete word
        Assert.Equal(new[] { AddressTable.Start }, Gather(data, 4, 5, 4)); // one word, tail partial
        Assert.All(Gather(data, 0, data.Length, 4),
            v => Assert.InRange(v, AddressTable.Start, AddressTable.Start + 1));
    }

    [Fact]
    public void Gather_words_clamps_to_the_buffer_and_ignores_a_bad_window()
    {
        var data = Words(4, AddressTable.Start);

        Assert.Equal(new[] { AddressTable.Start }, Gather(data, 0, data.Length + 100, 4));
        Assert.Empty(Gather(data, -4, 8, 4));
        Assert.Empty(Gather(data, int.MaxValue - 3, 10, 4));
        Assert.Empty(Gather(data, data.Length, 4, 4));
    }

    [Fact]
    public void Gather_words_keeps_a_big_whose_low_word_matches_a_token()
    {
        // Conservative: a 64-bit value whose low word is a token retains it.
        var data = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(data, AddressTable.Start | (1L << 32));
        var live = new HashSet<int>();
        AddressTable.GatherWords(data, 0, data.Length, 8, live);
        Assert.Equal(new[] { AddressTable.Start }, live);
    }

    [Fact]
    public void Gather_words_rejects_a_bad_word_size_or_arguments()
    {
        var data = new byte[8];
        var live = new HashSet<int>();
        var ex = Assert.Throws<ArgumentOutOfRangeException>(
            () => AddressTable.GatherWords(data, 0, 8, 2, live));
        Assert.Equal("wordBytes", ex.ParamName);
        Assert.Throws<ArgumentNullException>(() => AddressTable.GatherWords(null!, 0, 8, 4, live));
        Assert.Throws<ArgumentNullException>(() => AddressTable.GatherWords(data, 0, 8, 4, null!));
    }

    private static HashSet<int> Gather(byte[] data, int offset, int length, int wordBytes)
    {
        var live = new HashSet<int>();
        AddressTable.GatherWords(data, offset, length, wordBytes, live);
        return live;
    }

    private static byte[] Words(int wordBytes, params int[] values)
    {
        var data = new byte[wordBytes * values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            if (wordBytes == 4)
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(i * 4), values[i]);
            else
                BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(i * 8), values[i]);
        }
        return data;
    }
}
