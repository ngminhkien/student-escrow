# MetaMask và ví blockchain hoạt động thế nào

Tài liệu này giải thích MetaMask là gì, nó làm gì khi bạn bấm xác nhận, và StudentEscrow dùng nó ra sao. Phần khái niệm ví, chữ ký và RPC ở mức tổng quan có trong mục 5 của `StudentEscrow_Hieu_ban_chat_Blockchain_va_Backend.pdf`; các tài liệu khác chỉ hướng dẫn thao tác MetaMask (`frontend/README.md`).

## 1. Tóm tắt

MetaMask **không chứa tiền**. Tiền nằm trên blockchain, được ghi theo địa chỉ ví. MetaMask giữ **khóa riêng (private key)**, thứ duy nhất chứng minh bạn có quyền dùng số tiền ở địa chỉ đó.

Có thể hình dung như sau:

| Khái niệm | Giống với | Ai được biết |
|---|---|---|
| Địa chỉ ví (`0x...`) | Số tài khoản | Công khai |
| Private key | Con dấu không thể làm giả | Chỉ bạn |
| Chữ ký | Dấu đóng lên một lệnh cụ thể | Công khai, không làm lộ con dấu |
| Blockchain | Sổ cái chung | Công khai |
| MetaMask | Người giữ con dấu, hỏi bạn trước mỗi lần đóng dấu | Chạy trên máy bạn |

Vì tiền không nằm trong MetaMask, khi gỡ MetaMask hay hỏng máy, tiền vẫn còn trên chain. Bạn chỉ cần khôi phục khóa ở một ví khác. Ngược lại, ai có khóa của bạn đều chuyển được tiền đi, dù không cần máy của bạn.

## 2. Khóa và địa chỉ được tạo ra thế nào

```
Cụm từ khôi phục (12 từ)
   │  chuẩn BIP-39 / BIP-44, đường dẫn m/44'/60'/0'/0/n
   ▼
Private key của tài khoản số n
   │  thuật toán đường cong elliptic secp256k1, chỉ đi một chiều
   ▼
Public key
   │  băm Keccak-256, lấy 20 byte cuối
   ▼
Địa chỉ 0x...
```

- **Một chiều:** từ private key tính ra địa chỉ rất dễ, còn từ địa chỉ không thể tính ngược ra khóa.
- **Tạo offline:** tạo ví không cần hỏi blockchain hay máy chủ nào. Địa chỉ chỉ "xuất hiện" trên chain khi có giao dịch liên quan.
- **Một cụm từ, nhiều tài khoản:** đổi số `n` là có tài khoản khác, nên chỉ cần sao lưu một cụm từ.
- **Lưu trữ:** MetaMask mã hóa cụm từ và khóa bằng mật khẩu bạn đặt, rồi lưu trong trình duyệt. Mật khẩu này chỉ mở khóa trên máy đó; nó không khôi phục được ví ở máy khác.

## 3. MetaMask làm ba việc khác nhau

Trang web giao tiếp với MetaMask qua provider mà extension đưa vào trình duyệt (chuẩn EIP-1193). Trang web **không bao giờ đọc được private key**; nó chỉ gửi yêu cầu, MetaMask hiện cửa sổ xác nhận, rồi trả về kết quả.

| Việc | Lệnh | Tốn gas? | Lên chain? | Kết quả |
|---|---|---|---|---|
| Kết nối | `eth_requestAccounts` | Không | Không | Trang web biết địa chỉ của bạn |
| Ký tin nhắn | `personal_sign` | Không | Không | Chữ ký chứng minh bạn sở hữu địa chỉ |
| Gửi giao dịch | `eth_sendTransaction` | Có | Có | Mã giao dịch (hash, còn gọi là TxID) |

Kết nối chỉ cho trang web **xem địa chỉ**, không cho quyền lấy tiền. Mỗi giao dịch vẫn phải được bạn xác nhận riêng.

## 4. Chuyện gì xảy ra khi bạn bấm xác nhận giao dịch

Ví dụ Buyer ký quỹ một đơn trong chế độ MetaMask:

1. **Tạo lệnh:** trang web tạo lệnh gọi `deposit(orderId)` kèm số ETH, rồi gửi cho MetaMask.
2. **Hỏi bạn:** MetaMask hiện địa chỉ nhận, số tiền và phí gas ước tính.
3. **Bổ sung thông tin:** MetaMask lấy nonce (số thứ tự giao dịch của ví, chống gửi lại) và giá gas từ node.
4. **Ký:** private key ký lên toàn bộ nội dung, trong đó có chain ID nên chữ ký không dùng lại được ở mạng khác. Sửa một ký tự thôi là chữ ký mất hiệu lực.
5. **Gửi:** giao dịch đã ký được gửi tới node qua RPC của mạng đang chọn. Ở dự án này là `http://127.0.0.1:8545`.
6. **Nhận hash:** bạn có mã giao dịch ngay lúc này, nhưng giao dịch **chưa chắc đã thành công**.
7. **Đưa vào block:** node thực thi contract. Mọi node kiểm tra được chữ ký từ đúng địa chỉ của bạn mà không cần biết khóa.
8. **Có biên nhận (receipt):** biên nhận cho biết thành công hay thất bại, nằm ở block nào, tốn bao nhiêu gas.

Giao dịch thất bại vẫn có hash và vẫn mất phí gas, vì vậy phải xem biên nhận chứ không chỉ xem có hash hay không.

## 5. MetaMask trong StudentEscrow

Người dùng chọn một trong hai loại khi đăng ký và không đổi được sau đó:

| | Hệ thống giữ ví hộ (mặc định) | Tự giữ ví bằng MetaMask |
|---|---|---|
| Ai giữ private key | Server, mã hóa AES-256-GCM trong SQL | Người dùng, trong trình duyệt |
| Ai ký giao dịch | Server, khi người dùng bấm thao tác | Người dùng, qua cửa sổ MetaMask |
| Số dư hiển thị | VND trong sổ cái SQL | ETH thật của ví trên chain |
| Nạp tiền qua cổng | Cộng VND vào sổ cái, ví nền tảng gửi ETH tương ứng vào ví | Ví nền tảng gửi ETH vào ví |
| Phí gas | Ví nền tảng trả | Người dùng trả |
| Nếu server bị xâm nhập | Khóa có nguy cơ bị lộ | Khóa không nằm trên server |
| Nếu mất cụm từ khôi phục | Không áp dụng | Mất quyền dùng ví vĩnh viễn |

Cả hai đều gửi cùng loại giao dịch tới cùng contract. Contract chỉ kiểm tra chữ ký đến từ địa chỉ nào, không biết ai đang giữ khóa. Đây cũng là khác biệt giữa ví trên sàn giao dịch (sàn giữ khóa giúp bạn) và ví tự quản (bạn tự giữ khóa).

**Các điểm dùng MetaMask trong code:**

- **Liên kết ví:** API tạo một thông điệp có nonce và thời gian, ví ký bằng `personal_sign`, API kiểm tra chữ ký (`backend/StudentEscrow.Application/Wallets/WalletService.cs`). Nonce khiến chữ ký cũ không dùng lại được, và thao tác này không tốn gas.
- **Gửi giao dịch:** `frontend/src/infrastructure/wallet/transactions.ts`.
- **Ví lưu ký ký trên server:** `NethereumChainGateway` trong `backend/StudentEscrow.Infrastructure/Wallets/ChainGateway.cs`.

**Đăng nhập khác với ký ví.** JWT chứng minh bạn là tài khoản nào trên ứng dụng và chỉ API đọc nó. Chữ ký ví mới có giá trị với contract, vì contract không đọc JWT.

## 6. Các ví Hardhat và việc import key

`npm run node` tạo sẵn 20 tài khoản từ một cụm từ công khai và in key ra terminal. Khi import một key vào MetaMask, bạn chỉ thêm con dấu đó vào ví chứ không chuyển tiền.

**Không bao giờ gửi tiền thật vào các địa chỉ này.** Key của chúng được công bố trên Internet, nên có bot quét và rút ngay tiền gửi vào các địa chỉ đó trên mạng thật.

## 7. An toàn khi dùng ví thật

- **Không đưa cụm từ khôi phục cho bất kỳ ai.** Không trang web hay nhân viên hỗ trợ chính thống nào cần nó.
- **Đọc kỹ cửa sổ xác nhận.** Rủi ro lớn nhất là tự ký lệnh độc hại, nhất là lệnh cấp quyền tiêu token (`approve`) không giới hạn.
- **Kiểm tra địa chỉ trang web.** Trang giả mạo có thể yêu cầu chữ ký giống hệt trang thật.
- **Giao dịch không đảo ngược được.** Không có bộ phận hoàn tiền nếu chuyển nhầm.
- **Tách ví:** dùng ví riêng cho thử nghiệm, và ví phần cứng cho số tiền lớn.

## 8. Lỗi thường gặp trong dự án

| Hiện tượng | Nguyên nhân | Cách xử lý |
|---|---|---|
| Số dư MetaMask sai sau khi khởi động lại node | Chain mới nhưng ví còn nhớ dữ liệu cũ | Xóa dữ liệu hoạt động của tài khoản trong cài đặt MetaMask |
| Giao dịch báo sai nonce | Nonce MetaMask nhớ không khớp với chain mới | Cách xử lý như trên |
| Báo sai ví | Địa chỉ đang chọn khác ví đã liên kết với tài khoản | Chọn đúng tài khoản trong MetaMask |
| Báo sai mạng | MetaMask không ở mạng chain ID 31337 | Chấp nhận yêu cầu chuyển mạng |
| Có hash nhưng đơn chưa cập nhật | Worker chưa đồng bộ, hoặc giao dịch thất bại | Xem receipt rồi chờ vài giây |
