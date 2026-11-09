using StudentEscrow.Application.Common;

namespace StudentEscrow.Application.Orders;

// What the Seller delivers, chosen by the Buyer. It is sealed into the hashed terms, so the Seller can only upload that kind of file.
public static class ProductTypes
{
    public const string Source = "source";
    public const string Document = "document";
    public static readonly IReadOnlyList<string> Allowed = [Source, Document];

    // Drafts sealed before this choice existed (terms version 2) deliver source code.
    public static string Of(string? productType) => productType ?? Source;

    public static string Normalize(string? productType) =>
        productType is null ? Source : Allowed.Contains(productType) ? productType
            : throw new ApplicationError("INVALID_PRODUCT_TYPE", "Loại sản phẩm phải là mã nguồn hoặc tài liệu.", 400);

    public static long Limit(string? productType) => Of(productType) == Document ? 20_000_000 : 50_000_000;

    public static IReadOnlyList<string> Extensions(string? productType) => Of(productType) == Document ? [".pdf", ".docx", ".pptx"] : [".zip"];
}
