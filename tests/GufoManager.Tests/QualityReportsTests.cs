using GufoManager.Core.Gufo;

namespace GufoManager.Tests;

/// <summary>0.11.0: links to Gufo's quality reports, only where Gufo publishes one.</summary>
public class QualityReportsTests
{
    [Theory]
    [InlineData("qwen4_35b_a3b", "built-in", "qwen4-35b-a3b")]
    [InlineData("qwen", "built-in", "qwen3.8-27b")]
    [InlineData("qwen38_flash_next", "built-in", "qwen3.8-flash-next")]
    [InlineData("embedding_gemma2", "built-in", "embeddinggemma-2")]
    [InlineData("qwen3_asr", "", "qwen3-asr")]
    [InlineData("qwen_image_21", "built-in", "qwen-image-2.1")]
    public void Built_in_models_link_to_their_report(string extension, string status, string folder) =>
        Assert.Equal($"https://github.com/gufo-org/gufo/blob/main/docs/internal/models/{folder}/QUALITY.md",
            QualityReports.Url(extension, status));

    [Theory]
    [InlineData("lfm3", "installed")]         // a community extension: no report we know of
    [InlineData("qwen", "installed")]         // same name, but not Gufo's built-in one
    [InlineData("upscale", "built-in")]       // no report published
    [InlineData("", "built-in")]
    [InlineData(null, null)]
    public void No_link_is_invented(string? extension, string? status) => Assert.Null(QualityReports.Url(extension, status));

    [Fact]
    public void A_catalog_model_uses_its_extension()
    {
        var m = new CatalogModel { Id = "qwen27-q8", Extension = "qwen", ExtensionStatus = "built-in" };
        Assert.EndsWith("/qwen3.8-27b/QUALITY.md", QualityReports.Url(m));
        Assert.Null(QualityReports.Url((CatalogModel?)null));
    }
}
