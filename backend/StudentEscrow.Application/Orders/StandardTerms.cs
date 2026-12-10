using System.Text;

namespace StudentEscrow.Application.Orders;

public sealed record StandardTermsDocument(string Version, string Title, string Text)
{
    public string Hash { get; } = OrderRules.Hash(Encoding.UTF8.GetBytes(Text));
}

// The hash of this text is sealed into every order's terms, so published versions must never be edited.
// To change the wording, add a new version here and make it Current; old orders keep resolving to the text they agreed to.
public static class StandardTerms
{
    public static readonly StandardTermsDocument Current = new("2026-12-v4", "Điều khoản giao dịch ký quỹ StudentEscrow",
        """
        1. Phạm vi
        Các điều khoản này áp dụng cho mọi đơn trên StudentEscrow. Cùng với nội dung công việc, tiêu chí nghiệm thu, số tiền, hạn giao và thời gian phản hồi ghi trên đơn, chúng tạo thành thỏa thuận giữa Buyer và Seller. Mã hash của toàn bộ thỏa thuận được ghi lên blockchain nên số tiền và hạn giao không thể sửa sau khi tạo đơn. Trước khi ký quỹ, muốn thay đổi thì hai bên hủy đơn và tạo đơn mới; sau khi ký quỹ, hai bên dùng phụ lục (mục 13) hoặc đơn phát sinh.

        2. Chấp nhận điều khoản
        Buyer đồng ý khi tích chọn đồng ý và lưu đơn. Seller đồng ý khi tích chọn đồng ý và xác nhận chấp nhận đơn; việc chấp nhận được ghi trên blockchain. Buyer chỉ ký quỹ được sau khi Seller chấp nhận. Trước khi ký quỹ, Buyer hoặc Seller có thể hủy đơn mà không mất phí nền tảng.

        3. Ký quỹ
        Buyer ký quỹ đúng số tiền ghi trên đơn. Tiền được khóa trong hợp đồng thông minh; nền tảng không có quyền rút khoản tiền này. Số tiền hiển thị theo tỷ giá cố định 1 ETH = 10.000 ₫, là tỷ giá quy đổi của bản demo, không phải giá thị trường.

        4. Bàn giao
        Seller tải lên một tệp sản phẩm duy nhất đúng loại ghi trên đơn và xác nhận bàn giao trước hạn giao: mã nguồn là một tệp .zip tối đa 50 MB; tài liệu là một tệp .pdf, .docx hoặc .pptx tối đa 20 MB, nhiều tài liệu thì gộp lại hoặc chọn loại mã nguồn. Mã hash của tệp được ghi lên blockchain. Buyer chỉ tải được sản phẩm sau khi Seller xác nhận bàn giao. Nền tảng chỉ kiểm tra loại và dung lượng tệp, không kiểm tra an toàn của mã nguồn; Buyer tự đọc mã và chạy trong môi trường cách ly.

        5. Nghiệm thu
        Buyer kiểm tra sản phẩm theo tiêu chí nghiệm thu trong thời gian phản hồi. Khi Buyer xác nhận nghiệm thu, tiền được thanh toán cho Seller. Hết thời gian phản hồi mà Buyer không xác nhận và không có tranh chấp, Seller có quyền nhận toàn bộ số tiền.

        6. Hoàn tiền
        Đã quá hạn giao mà Seller chưa xác nhận bàn giao, số tiền ký quỹ được hoàn đầy đủ cho Buyer và không tính phí nền tảng.

        7. Tranh chấp và phân xử
        Sau khi Seller bàn giao, Buyer hoặc Seller có thể mở tranh chấp trong thời gian phản hồi và cung cấp bằng chứng. Arbiter của đơn do nền tảng chỉ định từ danh sách nền tảng quản lý và được Seller chấp nhận cùng các điều khoản này. Arbiter quyết định tỷ lệ chia tiền dựa trên thỏa thuận và bằng chứng; quyết định được hợp đồng thông minh thi hành ngay và không thể đảo ngược. Arbiter đã bị gỡ khỏi danh sách không thể phân xử nữa. Quá 30 ngày kể từ khi mở tranh chấp mà chưa có phán quyết, bất kỳ ai cũng có thể yêu cầu chia đôi số tiền.

        8. Phí
        Phí nền tảng là 1% trên phần tiền Seller được nhận; phần hoàn cho Buyer không tính phí. Với ví lưu ký, nền tảng trả phí gas. Với ví tự giữ như MetaMask, người ký tự trả phí gas.

        9. Trách nhiệm của các bên
        Mỗi bên tự chịu trách nhiệm về tính chính xác của thông tin mình cung cấp. Seller bảo đảm có quyền bàn giao sản phẩm. Các bên không tải lên nội dung vi phạm pháp luật, phần mềm độc hại hoặc dữ liệu cá nhân của người khác khi chưa được phép, và chỉ nộp bằng chứng trung thực. Không đăng hay nhận làm: đáp án bài thi đang diễn ra, tài liệu vi phạm bản quyền, phần mềm bẻ khóa, công cụ tấn công hệ thống.

        11. Quyền đối với sản phẩm và hỗ trợ
        Đơn ghi một trong hai cách: chuyển quyền sở hữu (Buyer sở hữu sản phẩm sau khi tiền được thanh toán cho Seller) hoặc cấp quyền sử dụng (Seller giữ quyền sở hữu, Buyer được dùng sản phẩm cho mục đích của mình, không bán lại). Danh sách bàn giao ghi trên đơn là những thứ Seller phải đưa vào tệp sản phẩm. Trong thời hạn hỗ trợ ghi trên đơn, tính từ khi đơn hoàn tất, Seller trả lời câu hỏi về cài đặt và sử dụng qua trò chuyện của đơn; hỗ trợ không bao gồm tính năng mới.

        12. Bản xem trước và vòng sửa
        Trước khi xác nhận bàn giao trên blockchain, Seller có thể gửi bản xem trước (ảnh hoặc PDF) trong trò chuyện. Buyer trả lời đạt, hoặc yêu cầu sửa kèm ghi chú. Số lần Buyer được yêu cầu sửa ghi trên đơn; hết số lần đó, các yêu cầu tiếp theo là thỏa thuận riêng của hai bên hoặc đơn phát sinh. Bản xem trước không thay cho bàn giao và không làm thay đổi hạn giao.

        13. Phụ lục điều chỉnh
        Sau khi ký quỹ và trước khi bàn giao, một bên có thể đề xuất phụ lục điều chỉnh phạm vi, tiêu chí nghiệm thu hoặc công nghệ; phụ lục không đổi số tiền và hạn giao. Phụ lục có hiệu lực khi bên còn lại bấm đồng ý trong 24 giờ. Phụ lục đã đồng ý không sửa được; mỗi phụ lục có mã hash nối với mã hash điều khoản của đơn và của phụ lục trước. Hợp đồng hiện hành gồm đơn gốc và các phụ lục theo thứ tự; Arbiter dùng hợp đồng hiện hành khi phân xử.

        14. Bảo hành
        Khi tạo đơn, Buyer có thể chọn giữ lại 10% tổng tiền thành một đơn bảo hành riêng, ký quỹ như đơn thường. Sau khi đơn chính hoàn tất, Seller bàn giao đơn bảo hành bằng chính sản phẩm đã giao; thời gian nghiệm thu của đơn bảo hành là thời gian bảo hành (14 ngày; với đơn demo tính bằng giây là 14 phút). Trong thời gian này Buyer báo lỗi qua trò chuyện; lỗi không được sửa thì Buyer mở tranh chấp trên đơn bảo hành. Hết thời gian mà không có tranh chấp, Seller nhận phần giữ lại. Seller không bắt đầu bảo hành trước hạn giao của đơn bảo hành thì Buyer được hoàn phần này.

        15. Chia mốc
        Khi tạo đơn, Buyer có thể chia công việc thành tối đa ba mốc. Mỗi mốc là một đơn riêng có nội dung, tiêu chí, số tiền và hạn giao riêng, được ký quỹ, bàn giao, nghiệm thu và tranh chấp độc lập. Hạn giao của mốc sau muộn hơn mốc trước.

        16. Tính chất thử nghiệm
        StudentEscrow là sản phẩm demo của môn học, chạy trên mạng blockchain thử nghiệm. ETH trên mạng này không có giá trị thực và nền tảng không phải dịch vụ tài chính được cấp phép. Việc nạp VND qua chuyển khoản ngân hàng chỉ dùng số tiền nhỏ để demo nội bộ và được hoàn lại sau buổi demo.
        """);

    // Superseded when software terms, amendments, previews, warranty and milestones were added (GĐ 11). Kept so orders made under it still resolve.
    private static readonly StandardTermsDocument V3 = new("2026-11-v3", "Điều khoản giao dịch ký quỹ StudentEscrow",
        """
        1. Phạm vi
        Các điều khoản này áp dụng cho mọi đơn trên StudentEscrow. Cùng với nội dung công việc, tiêu chí nghiệm thu, số tiền, hạn giao và thời gian phản hồi ghi trên đơn, chúng tạo thành thỏa thuận giữa Buyer và Seller. Mã hash của toàn bộ thỏa thuận được ghi lên blockchain nên không thể sửa sau khi tạo đơn; muốn thay đổi, hai bên hủy đơn và tạo đơn mới.

        2. Chấp nhận điều khoản
        Buyer đồng ý khi tích chọn đồng ý và lưu đơn. Seller đồng ý khi tích chọn đồng ý và xác nhận chấp nhận đơn; việc chấp nhận được ghi trên blockchain. Buyer chỉ ký quỹ được sau khi Seller chấp nhận. Trước khi ký quỹ, Buyer hoặc Seller có thể hủy đơn mà không mất phí nền tảng.

        3. Ký quỹ
        Buyer ký quỹ đúng số tiền ghi trên đơn. Tiền được khóa trong hợp đồng thông minh; nền tảng không có quyền rút khoản tiền này. Số tiền hiển thị theo tỷ giá cố định 1 ETH = 10.000 ₫, là tỷ giá quy đổi của bản demo, không phải giá thị trường.

        4. Bàn giao
        Seller tải lên một tệp sản phẩm duy nhất đúng loại ghi trên đơn và xác nhận bàn giao trước hạn giao: mã nguồn là một tệp .zip tối đa 50 MB; tài liệu là một tệp .pdf, .docx hoặc .pptx tối đa 20 MB, nhiều tài liệu thì gộp lại hoặc chọn loại mã nguồn. Mã hash của tệp được ghi lên blockchain. Buyer chỉ tải được sản phẩm sau khi Seller xác nhận bàn giao. Nền tảng chỉ kiểm tra loại và dung lượng tệp, không kiểm tra an toàn của mã nguồn; Buyer tự đọc mã và chạy trong môi trường cách ly.

        5. Nghiệm thu
        Buyer kiểm tra sản phẩm theo tiêu chí nghiệm thu trong thời gian phản hồi. Khi Buyer xác nhận nghiệm thu, tiền được thanh toán cho Seller. Hết thời gian phản hồi mà Buyer không xác nhận và không có tranh chấp, Seller có quyền nhận toàn bộ số tiền.

        6. Hoàn tiền
        Đã quá hạn giao mà Seller chưa xác nhận bàn giao, số tiền ký quỹ được hoàn đầy đủ cho Buyer và không tính phí nền tảng.

        7. Tranh chấp và phân xử
        Sau khi Seller bàn giao, Buyer hoặc Seller có thể mở tranh chấp trong thời gian phản hồi và cung cấp bằng chứng. Arbiter của đơn do nền tảng chỉ định từ danh sách nền tảng quản lý và được Seller chấp nhận cùng các điều khoản này. Arbiter quyết định tỷ lệ chia tiền dựa trên thỏa thuận và bằng chứng; quyết định được hợp đồng thông minh thi hành ngay và không thể đảo ngược. Arbiter đã bị gỡ khỏi danh sách không thể phân xử nữa. Quá 30 ngày kể từ khi mở tranh chấp mà chưa có phán quyết, bất kỳ ai cũng có thể yêu cầu chia đôi số tiền.

        8. Phí
        Phí nền tảng là 1% trên phần tiền Seller được nhận; phần hoàn cho Buyer không tính phí. Với ví lưu ký, nền tảng trả phí gas. Với ví tự giữ như MetaMask, người ký tự trả phí gas.

        9. Trách nhiệm của các bên
        Mỗi bên tự chịu trách nhiệm về tính chính xác của thông tin mình cung cấp. Seller bảo đảm có quyền bàn giao sản phẩm. Các bên không tải lên nội dung vi phạm pháp luật, phần mềm độc hại hoặc dữ liệu cá nhân của người khác khi chưa được phép, và chỉ nộp bằng chứng trung thực. Không đăng hay nhận làm: đáp án bài thi đang diễn ra, tài liệu vi phạm bản quyền, phần mềm bẻ khóa, công cụ tấn công hệ thống.

        10. Tính chất thử nghiệm
        StudentEscrow là sản phẩm demo của môn học, chạy trên mạng blockchain thử nghiệm. ETH trên mạng này không có giá trị thực và nền tảng không phải dịch vụ tài chính được cấp phép. Việc nạp VND qua chuyển khoản ngân hàng chỉ dùng số tiền nhỏ để demo nội bộ và được hoàn lại sau buổi demo.
        """);


    // Superseded when the Buyer started choosing the product type (source code or document). Kept so orders made under it still resolve.
    private static readonly StandardTermsDocument V2 = new("2026-11-v2", "Điều khoản giao dịch ký quỹ StudentEscrow",
        """
        1. Phạm vi
        Các điều khoản này áp dụng cho mọi đơn trên StudentEscrow. Cùng với nội dung công việc, tiêu chí nghiệm thu, số tiền, hạn giao và thời gian phản hồi ghi trên đơn, chúng tạo thành thỏa thuận giữa Buyer và Seller. Mã hash của toàn bộ thỏa thuận được ghi lên blockchain nên không thể sửa sau khi tạo đơn; muốn thay đổi, hai bên hủy đơn và tạo đơn mới.

        2. Chấp nhận điều khoản
        Buyer đồng ý khi tích chọn đồng ý và lưu đơn. Seller đồng ý khi tích chọn đồng ý và xác nhận chấp nhận đơn; việc chấp nhận được ghi trên blockchain. Buyer chỉ ký quỹ được sau khi Seller chấp nhận. Trước khi ký quỹ, Buyer hoặc Seller có thể hủy đơn mà không mất phí nền tảng.

        3. Ký quỹ
        Buyer ký quỹ đúng số tiền ghi trên đơn. Tiền được khóa trong hợp đồng thông minh; nền tảng không có quyền rút khoản tiền này. Số tiền hiển thị theo tỷ giá cố định 1 ETH = 10.000 ₫, là tỷ giá quy đổi của bản demo, không phải giá thị trường.

        4. Bàn giao
        Seller tải lên một tệp ZIP sản phẩm duy nhất và xác nhận bàn giao trước hạn giao; mã hash của tệp được ghi lên blockchain. Buyer chỉ tải được sản phẩm sau khi Seller xác nhận bàn giao.

        5. Nghiệm thu
        Buyer kiểm tra sản phẩm theo tiêu chí nghiệm thu trong thời gian phản hồi. Khi Buyer xác nhận nghiệm thu, tiền được thanh toán cho Seller. Hết thời gian phản hồi mà Buyer không xác nhận và không có tranh chấp, Seller có quyền nhận toàn bộ số tiền.

        6. Hoàn tiền
        Đã quá hạn giao mà Seller chưa xác nhận bàn giao, số tiền ký quỹ được hoàn đầy đủ cho Buyer và không tính phí nền tảng.

        7. Tranh chấp và phân xử
        Sau khi Seller bàn giao, Buyer hoặc Seller có thể mở tranh chấp trong thời gian phản hồi và cung cấp bằng chứng. Arbiter của đơn được Buyer chọn từ danh sách do nền tảng quản lý và được Seller chấp nhận cùng các điều khoản này. Arbiter quyết định tỷ lệ chia tiền dựa trên thỏa thuận và bằng chứng; quyết định được hợp đồng thông minh thi hành ngay và không thể đảo ngược. Arbiter đã bị gỡ khỏi danh sách không thể phân xử nữa. Quá 30 ngày kể từ khi mở tranh chấp mà chưa có phán quyết, bất kỳ ai cũng có thể yêu cầu chia đôi số tiền.

        8. Phí
        Phí nền tảng là 1% trên phần tiền Seller được nhận; phần hoàn cho Buyer không tính phí. Với ví lưu ký, nền tảng trả phí gas. Với ví tự giữ như MetaMask, người ký tự trả phí gas.

        9. Trách nhiệm của các bên
        Mỗi bên tự chịu trách nhiệm về tính chính xác của thông tin mình cung cấp. Seller bảo đảm có quyền bàn giao sản phẩm. Các bên không tải lên nội dung vi phạm pháp luật, phần mềm độc hại hoặc dữ liệu cá nhân của người khác khi chưa được phép, và chỉ nộp bằng chứng trung thực.

        10. Tính chất thử nghiệm
        StudentEscrow là sản phẩm demo của môn học, chạy trên mạng blockchain thử nghiệm. ETH trên mạng này không có giá trị thực và nền tảng không phải dịch vụ tài chính được cấp phép. Việc nạp VND qua chuyển khoản ngân hàng chỉ dùng số tiền nhỏ để demo nội bộ và được hoàn lại sau buổi demo.
        """);

    // Superseded by Current when the demo rate changed to 1 ETH = 10.000 ₫. Kept so orders made under it still resolve.
    private static readonly StandardTermsDocument V1 = new("2026-11-v1", "Điều khoản giao dịch ký quỹ StudentEscrow",
        """
        1. Phạm vi
        Các điều khoản này áp dụng cho mọi đơn trên StudentEscrow. Cùng với nội dung công việc, tiêu chí nghiệm thu, số tiền, hạn giao và thời gian phản hồi ghi trên đơn, chúng tạo thành thỏa thuận giữa Buyer và Seller. Mã hash của toàn bộ thỏa thuận được ghi lên blockchain nên không thể sửa sau khi tạo đơn; muốn thay đổi, hai bên hủy đơn và tạo đơn mới.

        2. Chấp nhận điều khoản
        Buyer đồng ý khi tích chọn đồng ý và lưu đơn. Seller đồng ý khi tích chọn đồng ý và xác nhận chấp nhận đơn; việc chấp nhận được ghi trên blockchain. Buyer chỉ ký quỹ được sau khi Seller chấp nhận. Trước khi ký quỹ, Buyer hoặc Seller có thể hủy đơn mà không mất phí nền tảng.

        3. Ký quỹ
        Buyer ký quỹ đúng số tiền ghi trên đơn. Tiền được khóa trong hợp đồng thông minh; nền tảng không có quyền rút khoản tiền này. Số tiền hiển thị theo tỷ giá cố định 1 ETH = 100.000.000 ₫, là tỷ giá quy đổi của bản demo, không phải giá thị trường.

        4. Bàn giao
        Seller tải lên một tệp ZIP sản phẩm duy nhất và xác nhận bàn giao trước hạn giao; mã hash của tệp được ghi lên blockchain. Buyer chỉ tải được sản phẩm sau khi Seller xác nhận bàn giao.

        5. Nghiệm thu
        Buyer kiểm tra sản phẩm theo tiêu chí nghiệm thu trong thời gian phản hồi. Khi Buyer xác nhận nghiệm thu, tiền được thanh toán cho Seller. Hết thời gian phản hồi mà Buyer không xác nhận và không có tranh chấp, Seller có quyền nhận toàn bộ số tiền.

        6. Hoàn tiền
        Đã quá hạn giao mà Seller chưa xác nhận bàn giao, số tiền ký quỹ được hoàn đầy đủ cho Buyer và không tính phí nền tảng.

        7. Tranh chấp và phân xử
        Sau khi Seller bàn giao, Buyer hoặc Seller có thể mở tranh chấp trong thời gian phản hồi và cung cấp bằng chứng. Arbiter của đơn được Buyer chọn từ danh sách do nền tảng quản lý và được Seller chấp nhận cùng các điều khoản này. Arbiter quyết định tỷ lệ chia tiền dựa trên thỏa thuận và bằng chứng; quyết định được hợp đồng thông minh thi hành ngay và không thể đảo ngược. Arbiter đã bị gỡ khỏi danh sách không thể phân xử nữa. Quá 30 ngày kể từ khi mở tranh chấp mà chưa có phán quyết, bất kỳ ai cũng có thể yêu cầu chia đôi số tiền.

        8. Phí
        Phí nền tảng là 1% trên phần tiền Seller được nhận; phần hoàn cho Buyer không tính phí. Với ví lưu ký, nền tảng trả phí gas. Với ví tự giữ như MetaMask, người ký tự trả phí gas.

        9. Trách nhiệm của các bên
        Mỗi bên tự chịu trách nhiệm về tính chính xác của thông tin mình cung cấp. Seller bảo đảm có quyền bàn giao sản phẩm. Các bên không tải lên nội dung vi phạm pháp luật, phần mềm độc hại hoặc dữ liệu cá nhân của người khác khi chưa được phép, và chỉ nộp bằng chứng trung thực.

        10. Tính chất thử nghiệm
        StudentEscrow là sản phẩm demo của môn học, chạy trên mạng blockchain thử nghiệm. ETH trên mạng này không có giá trị thực và nền tảng không phải dịch vụ tài chính được cấp phép. Không dùng để giao dịch bằng tiền thật.
        """);

    private static readonly StandardTermsDocument[] Published = [Current, V3, V2, V1];

    public static StandardTermsDocument? Find(string? version) => Published.FirstOrDefault(document => document.Version == version);
}
