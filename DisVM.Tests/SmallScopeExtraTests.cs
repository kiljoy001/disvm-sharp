using DisVM;

namespace DisVM.Tests;

public sealed class SmallScopeExtraTests
{
    [Fact]
    public void DisReader_null_data_throws_argument_null()
    {
        var ex = Assert.Throws<ArgumentNullException>(() => new DisReader(null!, "s"));
        Assert.Equal("data", ex.ParamName);
    }

    [Fact]
    public void WordLayout_pointer_slot_null_type_throws_even_for_negative_slot()
    {
        var layout = new WordLayout(WordSize.Bits32);
        Assert.Equal("type", Assert.Throws<ArgumentNullException>(() => layout.IsPointerSlot(null!, 0)).ParamName);
        Assert.Equal("type", Assert.Throws<ArgumentNullException>(() => layout.IsPointerSlot(null!, -1)).ParamName);
    }
}
