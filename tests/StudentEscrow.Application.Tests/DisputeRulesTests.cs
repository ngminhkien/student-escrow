using StudentEscrow.Application.Common;
using StudentEscrow.Application.Orders;
using Xunit;

namespace StudentEscrow.Application.Tests;

public sealed class DisputeRulesTests
{
    [Theory]
    [InlineData("Buyer", "Funded", true)]
    [InlineData("Seller", "Delivered", true)]
    [InlineData("Buyer", "Disputed", true)]
    [InlineData("Buyer", "Created", false)]
    [InlineData("Seller", "Completed", false)]
    [InlineData("Arbiter", "Delivered", false)]
    public void OnlyPartiesOpenAndOnlyWhileTheChainAllowsIt(string role, string state, bool allowed) =>
        Assert.Equal(allowed, DisputeRules.CanOpen(role, state));

    [Theory]
    [InlineData("", "Mô tả đủ dài rồi")]
    [InlineData("made_up", "Mô tả đủ dài rồi")]
    [InlineData("other", "ngắn")]
    public void ADisputeNeedsAKnownReasonAndADescription(string reason, string detail) =>
        Assert.Throws<ApplicationError>(() => DisputeRules.Validate(new OpenDisputeRequest { Reason = reason, Detail = detail }));

    [Theory]
    [InlineData("Arbiter", "Gửi bằng chứng", 24)]
    [InlineData("Seller", "abc", 24)]
    [InlineData("Seller", "Gửi bằng chứng", 0)]
    [InlineData("Both", "Gửi bằng chứng", 169)]
    public void AnEvidenceRequestNamesAPartyATextAndADeadline(string from, string text, int hours) =>
        Assert.Throws<ApplicationError>(() => DisputeRules.Validate(new EvidenceRequest { RequestedFrom = from, Text = text, DueHours = hours }));
}
