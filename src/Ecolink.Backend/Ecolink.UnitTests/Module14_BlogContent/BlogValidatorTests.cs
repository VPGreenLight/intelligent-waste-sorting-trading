using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module14_BlogContent;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class BlogValidatorTests
{
    // ═════════ Blog ═════════
    private readonly SaveBlogPostRequestValidator _blog = new();
    private static SaveBlogPostRequest Post() => new() { Title = "Tieu de bai viet hop le" };

    [Theory]
    [InlineData(9, true)]
    [InlineData(10, false)]
    [InlineData(150, false)]
    [InlineData(151, true)]
    public void Blog_Title_Length10To150(int len, bool expectError)
    {
        var m = Post(); m.Title = Str(len);
        Has(_blog, m, nameof(m.Title)).Should().Be(expectError);
    }

    [Fact]
    public void Blog_Title_Whitespace_Fails()
    {
        var m = Post(); m.Title = "            ";
        Has(_blog, m, nameof(m.Title)).Should().BeTrue();
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Blog_Tags_Max5(int count, bool expectError)
    {
        var m = Post(); m.Tags = Enumerable.Range(0, count).Select(i => "t" + i).ToList();
        Has(_blog, m, nameof(m.Tags)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void Blog_Summary_MaxLength(int len, bool expectError)
    {
        var m = Post(); m.Summary = Str(len);
        Has(_blog, m, nameof(m.Summary)).Should().Be(expectError);
    }

    [Fact]
    public void Blog_Draft_DoesNotRequireCoverOrContent() => IsValid(_blog, Post()).Should().BeTrue();

    [Fact]
    public void Blog_Submit_RequiresCoverAndContent()
    {
        var m = Post(); m.SubmitForApproval = true;
        Has(_blog, m, nameof(m.CoverImageUrl)).Should().BeTrue();
        Has(_blog, m, nameof(m.Content)).Should().BeTrue();
    }

    [Fact]
    public void Blog_Submit_WithCoverAndContent_Passes()
    {
        var m = Post(); m.SubmitForApproval = true; m.CoverImageUrl = "https://x/y.jpg"; m.Content = "<p>noi dung</p>";
        IsValid(_blog, m).Should().BeTrue();
    }

    // ───── RejectBlogPostRequestValidator ─────
    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Can sua lai", true)]
    public void RejectBlog_Feedback_Required(string fb, bool valid)
        => IsValid(new RejectBlogPostRequestValidator(), new RejectBlogPostRequest { Feedback = fb }).Should().Be(valid);

    [Theory]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void RejectBlog_Feedback_MaxLength(int len, bool valid)
        => IsValid(new RejectBlogPostRequestValidator(), new RejectBlogPostRequest { Feedback = Str(len) }).Should().Be(valid);

    // ───── ReviewBlogPostRequestValidator ─────
    private readonly ReviewBlogPostRequestValidator _rb = new();

    [Theory]
    [InlineData("approve", null, null, true)]
    [InlineData("APPROVED", null, null, true)]
    [InlineData("publish", null, null, true)]
    [InlineData("published", null, null, true)]
    [InlineData("reject", null, "Sai nội dung", true)]
    [InlineData("rejected", null, "Sai nội dung", true)]
    [InlineData("reject", null, null, false)]        // reject phải có feedback
    [InlineData("hide", null, null, false)]          // action lạ
    [InlineData(null, true, null, true)]             // Approve=true, không Action
    [InlineData(null, false, "Lý do", true)]
    [InlineData(null, false, null, false)]           // Approve=false cần feedback
    [InlineData(null, null, null, false)]            // không có quyết định
    public void ReviewBlog_Decision_Matrix(string? action, bool? approve, string? feedback, bool valid)
    {
        var m = new ReviewBlogPostRequest { Action = action, Approve = approve, Feedback = feedback };
        IsValid(_rb, m).Should().Be(valid);
    }
}
