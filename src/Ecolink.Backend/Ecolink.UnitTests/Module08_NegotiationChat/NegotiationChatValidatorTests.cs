using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module08_NegotiationChat;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class NegotiationChatValidatorTests
{
    // ═════════ Negotiation chat ═════════
    private readonly SendChatMessageRequestValidator _chat = new();

    [Theory]
    [InlineData("Text", "Xin chào", null, true)]
    [InlineData("text", "Xin chào", null, true)]
    [InlineData("Text", "", null, false)]
    [InlineData("Text", null, null, false)]
    [InlineData("Image", null, "https://cdn/x.jpg", true)]
    [InlineData("Image", "Chú thích", "https://cdn/x.jpg", true)]
    [InlineData("Image", null, "", false)]
    [InlineData("Image", null, null, false)]
    [InlineData("Proposal", "x", null, false)]       // đề xuất giá phải đi qua /proposals
    [InlineData("", "x", null, false)]
    [InlineData(null, "x", null, false)]
    public void Chat_MessageType_Matrix(string? type, string? content, string? url, bool valid)
    {
        var m = new SendChatMessageRequest { MessageType = type!, MessageContent = content, AttachmentUrl = url };
        IsValid(_chat, m).Should().Be(valid);
    }

    [Theory]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void Chat_Text_MaxLength2000(int len, bool valid)
        => IsValid(_chat, new SendChatMessageRequest { MessageType = "Text", MessageContent = Str(len) }).Should().Be(valid);

    [Theory]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void Chat_ImageCaption_MaxLength500(int len, bool valid)
        => IsValid(_chat, new SendChatMessageRequest { MessageType = "Image", AttachmentUrl = "https://x/y.png", MessageContent = Str(len) }).Should().Be(valid);

    [Theory]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void Chat_ImageUrl_MaxLength1000(int len, bool valid)
        => IsValid(_chat, new SendChatMessageRequest { MessageType = "Image", AttachmentUrl = Str(len) }).Should().Be(valid);

    // ───── SendProposalRequestValidator ─────
    private readonly SendProposalRequestValidator _prop = new();
    private static SendProposalRequest Prop() => new() { ProposedPricePerKg = 5000m, ProposedWeightKg = 10m, ProposedTimeSlot = "2026-12-01 (08:00 - 10:00)" };

    [Fact] public void Proposal_Valid_Passes() => IsValid(_prop, Prop()).Should().BeTrue();

    [Theory]
    [InlineData("0", true)]
    [InlineData("-1", true)]
    [InlineData("0.01", false)]
    [InlineData("10000000", false)]
    [InlineData("10000000.01", true)]
    public void Proposal_Price_Boundary(string price, bool expectError)
    {
        var m = Prop(); m.ProposedPricePerKg = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture);
        Has(_prop, m, nameof(m.ProposedPricePerKg)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("0.1", false)]
    [InlineData("100000", false)]
    [InlineData("100000.1", true)]
    public void Proposal_Weight_Boundary(string kg, bool expectError)
    {
        var m = Prop(); m.ProposedWeightKg = decimal.Parse(kg, System.Globalization.CultureInfo.InvariantCulture);
        Has(_prop, m, nameof(m.ProposedWeightKg)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(150, false)]
    [InlineData(151, true)]
    public void Proposal_TimeSlot_Length(int len, bool expectError)
    {
        var m = Prop(); m.ProposedTimeSlot = Str(len);
        Has(_prop, m, nameof(m.ProposedTimeSlot)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(51, true)]
    public void Proposal_CategoryCode_MaxLength(int len, bool expectError)
    {
        var m = Prop(); m.CategoryCode = Str(len);
        Has(_prop, m, nameof(m.CategoryCode)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(300, false)]
    [InlineData(301, true)]
    public void Proposal_PickupAddress_MaxLength(int len, bool expectError)
    {
        var m = Prop(); m.PickupAddress = Str(len);
        Has(_prop, m, nameof(m.PickupAddress)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(1000, false)]
    [InlineData(1001, true)]
    public void Proposal_Note_MaxLength(int len, bool expectError)
    {
        var m = Prop(); m.Note = Str(len);
        Has(_prop, m, nameof(m.Note)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void RespondProposal_Note_MaxLength(int len, bool valid)
        => IsValid(new RespondProposalRequestValidator(), new RespondProposalRequest { IsAccepted = true, ResponseNote = Str(len) }).Should().Be(valid);
}
