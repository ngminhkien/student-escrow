// What the Seller delivers, chosen by the Buyer and sealed into the terms. backend ProductTypes holds the rules that count.
export type ProductType = "source" | "document";
export const PRODUCT_TYPES: { value: ProductType; label: string }[] = [
  { value: "source", label: "Mã nguồn (.zip, tối đa 50 MB)" },
  { value: "document", label: "Tài liệu (.pdf, .docx, .pptx, tối đa 20 MB)" }
];

// Drafts sealed before the choice existed have no type and deliver source code.
export function product(draft: { productType?: string | null }) {
  const document = draft.productType === "document";
  return {
    document,
    // Short name used in sentences: "Tải ZIP", "Tải tài liệu".
    file: document ? "tài liệu" : "ZIP",
    fileFull: document ? "tài liệu" : "ZIP mã nguồn",
    accept: document ? ".pdf,.docx,.pptx" : ".zip",
    extensions: document ? ["pdf", "docx", "pptx"] : ["zip"],
    limit: document ? 20_000_000 : 50_000_000
  };
}

// Starting text for the acceptance criteria, by what the Seller delivers.
export const CRITERIA_TEMPLATES: Record<ProductType, string> = {
  source: `- Sản phẩm đúng phạm vi đã mô tả ở trên.
- Mã nguồn chạy được theo hướng dẫn đi kèm trong tệp ZIP.
- Không có lỗi nghiêm trọng làm hỏng chức năng chính.
- Bàn giao đủ tài liệu và tài nguyên cần thiết.`,
  document: `- Tài liệu đúng phạm vi và yêu cầu đã mô tả ở trên.
- Đủ các phần đã thỏa thuận, trình bày rõ ràng.
- Nội dung tự soạn, ghi nguồn khi trích dẫn.
- Một file PDF, DOCX hoặc PPTX.`
};
