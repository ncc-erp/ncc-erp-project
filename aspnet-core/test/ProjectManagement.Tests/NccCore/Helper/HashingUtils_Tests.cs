using ProjectManagement.Utils;
using Xunit;

namespace ProjectManagement.Tests.NccCore.Helper
{
    public class HashingUtils_Tests
    {
        [Fact]
        public void SecretEquals_SameSecret_ReturnsTrue()
        {
            Assert.True(HashingUtils.SecretEquals("s3cr3t-Key", "s3cr3t-Key"));
        }

        [Theory]
        [InlineData("s3cr3t-Key", "s3cr3t-KeY")]
        [InlineData("s3cr3t-Key", "s3cr3t-Ke")]
        [InlineData("s3cr3t-Key", "s3cr3t-Key ")]
        [InlineData("s3cr3t-Key", "")]
        [InlineData("s3cr3t-Key", null)]
        public void SecretEquals_DifferentSecret_ReturnsFalse(string expected, string provided)
        {
            Assert.False(HashingUtils.SecretEquals(expected, provided));
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void SecretEquals_NoConfiguredSecret_NeverMatches(string expected, string provided)
        {
            // An unset security code must not let requests without the header through.
            Assert.False(HashingUtils.SecretEquals(expected, provided));
        }
    }
}
