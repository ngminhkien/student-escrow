# StudentEscrow

Sàn giao dịch sản phẩm số cho sinh viên (thiết kế, lập trình, tài liệu), trong đó **tiền được giữ bằng hợp đồng thông minh ký quỹ (escrow)**. Buyer khóa tiền vào contract trước khi Seller làm việc. Seller bàn giao, Buyer nghiệm thu thì tiền mới về Seller. Khi hai bên tranh chấp, một Arbiter do nền tảng duyệt sẽ phân xử. Không bên nào, kể cả nền tảng, có thể tự ý lấy tiền đang khóa.

> Đây là đồ án môn học, chạy trên blockchain local (Hardhat), dùng tỷ giá demo **1 ETH = 10.000 ₫**. Đây không phải sản phẩm thương mại, và điều khoản trong app chưa được rà soát pháp lý.

## Chức năng chính

| Nhóm | Mô tả ngắn |
|---|---|
| **Ký quỹ on-chain** | Contract `Escrow.sol` xử lý trọn vòng đời: tạo đơn → Seller chấp nhận → ký quỹ → bàn giao (hash SHA-256 của file) → nghiệm thu, tranh chấp, hoàn tiền khi quá hạn hoặc chia tiền theo phán quyết. Phí nền tảng là 1% trên phần Seller nhận. |
| **Hai loại ví** | *Ví lưu ký*: server sinh khóa, mã hóa AES-256-GCM và ký giao dịch thay người dùng, số dư nằm trong sổ cái SQL. *Ví tự giữ*: người dùng ký bằng MetaMask. Hai loại ví giao dịch được với nhau trong cùng một đơn. |
| **Sàn giao dịch** | Buyer đăng yêu cầu, Seller đã xác minh gửi đề xuất (giá, thời gian), Buyer xem hồ sơ Seller rồi chọn một đề xuất để tạo đơn. |
| **Chat theo đơn** | Buyer và Seller nhắn tin và gửi file bằng chứng. Arbiter chỉ vào được khi có tranh chấp. Tin hệ thống lấy từ sự kiện chain. Không có chức năng sửa hay xóa tin. |
| **Tranh chấp** | Bên mở tranh chấp phải nêu lý do. Arbiter yêu cầu bằng chứng có hạn, xem hồ sơ và nhật ký tải file, rồi ra phán quyết chia tỷ lệ kèm lý do. Sau 30 ngày không có phán quyết thì tiền tự chia đôi. |
| **Hợp đồng phần mềm** | Điều khoản về quyền sở hữu, số lần sửa và thời gian hỗ trợ. Phụ lục có hash nối chuỗi. Có bản xem trước, giữ lại 10% bảo hành, chia tối đa 3 mốc, và hợp đồng tổng hợp in ra PDF. |
| **Nạp tiền và rút tiền** | Nạp qua SePay (chuyển khoản VietQR, webhook qua ngrok) hoặc qua cổng giả lập. Kế toán chuyển khoản trả yêu cầu rút. Có đối soát ngân hàng với sổ cái. Mọi khoản ghi sổ đều có khóa chống ghi trùng. |
| **eKYC chạy local** | Đọc mã QR trên CCCD, kiểm tra đủ 18 tuổi, chống trùng CCCD bằng HMAC. Webcam ra 3 thử thách (MediaPipe). Server chạy mô hình ONNX để phát hiện mặt (SCRFD), so khuôn mặt (ArcFace) và chống giả mạo (MiniFASNet), rồi tự duyệt, từ chối hoặc chuyển Admin xét. |
| **Điểm rủi ro** | Logistic Regression (ML.NET) chấm điểm 0–100 cho từng đơn, có baseline theo luật làm dự phòng. Chỉ Admin xem và chỉ dùng để cảnh báo. |
| **AI hỗ trợ** | Google Gemini gợi ý tiêu chí nghiệm thu, tóm tắt tranh chấp cho Arbiter và kiểm duyệt bài đăng. Mọi nội dung đi qua `PrivacyFilter` để che thông tin cá nhân trước khi gửi. |
| **Minh bạch** | Mỗi giao dịch có biên lai đọc thẳng từ node. Admin xem được bảng đối chiếu SQL với chain. |

Vai trò: **Buyer**, **Seller**, **Arbiter/Admin** (xác minh ví, phân xử, kiểm duyệt), **Kế toán** (xử lý tiền thật).

## Công nghệ

| Lớp | Công nghệ |
|---|---|
| Blockchain | Solidity 0.8.28, OpenZeppelin 5 (AccessControl, ReentrancyGuard, Math), Hardhat 3, ethers.js 6 |
| Backend | .NET 10, ASP.NET Core Web API, kiến trúc 4 lớp (Domain / Application / Infrastructure / API), JWT, rate limiting, Swagger |
| Dữ liệu | SQL Server, Entity Framework Core 10 (migration), khóa ứng dụng `sp_getapplock` |
| Kết nối chain | Nethereum 6 (ký giao dịch, đọc event), worker nền đồng bộ event vào SQL (checkpoint, chống trùng, xử lý reorg) |
| Frontend | React 19, TypeScript 5.9, Vite 8, ethers 6 + MetaMask (EIP-1193), MediaPipe Tasks Vision |
| AI / ML | ML.NET 5 (Logistic Regression), ONNX Runtime 1.31 (SCRFD, ArcFace, MiniFASNet), Google Gemini REST API |
| Xử lý ảnh | SkiaSharp, ZXing.Net (đọc QR) |
| Thanh toán | SePay webhook, VietQR, ngrok (chỉ mở đường webhook) |
| Bảo mật | ASP.NET Core PasswordHasher, AES-256-GCM, HMAC-SHA256, chữ ký ECDSA (secp256k1) |
| Kiểm thử | xUnit (có test SQL thật), Hardhat test (Escrow.sol phủ 100% dòng), Playwright (unit + UI + e2e), smoke test trên chain thật |

## Kiến trúc tóm tắt

```text
React + MetaMask ──HTTP/JWT──► ASP.NET Core API ──EF Core──► SQL Server
       │                              │   ▲
       │ ký giao dịch (ví tự giữ)      │   │ worker đồng bộ event
       ▼                              ▼   │
                 Hardhat node ── Escrow.sol (nguồn sự thật về tiền và trạng thái)
```

Contract là nguồn sự thật về tiền và trạng thái đơn. SQL chỉ lưu bản sao từ event đã xác thực, cùng dữ liệu ngoài chain: nội dung đơn, file, chat, sổ cái và KYC. Trên chain chỉ lưu hash của điều khoản và của file bàn giao.

## Chạy nhanh

Yêu cầu: .NET 10 SDK, Node.js 22 hoặc 24, SQL Server (instance mặc định trong cấu hình là `.\MINHKIEN1`), Windows PowerShell.

```powershell
.\scripts\demo-run.ps1            # chain mới, deploy contract, dọn DB, bật API (5180) và frontend (5173)
.\scripts\demo-run.ps1 -Restart   # tắt các tiến trình đang chạy rồi chạy lại
```

Cấu hình riêng của máy (chuỗi kết nối SQL, SePay, khóa Gemini) đặt trong `backend/StudentEscrow.API/appsettings.Local.json`. Tệp này không được commit; mẫu ở `appsettings.Local.example.json`.

Kiểm thử:

```powershell
.\scripts\dotnet.ps1 test StudentEscrow.slnx       # backend
cd frontend; npm test; npm run test:ui            # frontend
cd blockchain; npm test                           # contract
```

## Thư mục

```text
backend/      API, Application, Domain, Infrastructure (.NET 10)
blockchain/   Escrow.sol, test Hardhat, deploy, smoke trên chain thật
frontend/     React + TypeScript + MetaMask, test Playwright
analytics/    huấn luyện ML.NET, mô hình đã lưu, dữ liệu giả lập
tests/        xUnit và chương trình smoke HTTP
scripts/      chạy demo, chạy backend, tải mô hình eKYC, ngrok
docs/         hướng dẫn chi tiết và kịch bản test
```

## Tài liệu chi tiết

- [docs/HUONG_DAN_CHI_TIET.md](docs/HUONG_DAN_CHI_TIET.md): cách chạy, cấu hình, luồng nạp và rút tiền, SePay, hợp đồng phần mềm, AI, eKYC.
- [blockchain/DESIGN.md](blockchain/DESIGN.md): đặc tả contract, các hàm, event và bất biến về tiền.
- [backend/ORDERS.md](backend/ORDERS.md): API đơn hàng, file, worker đồng bộ.
- [frontend/README.md](frontend/README.md): giao diện và test trình duyệt.
- [analytics/README.md](analytics/README.md): mô hình rủi ro, số liệu và giới hạn.
- [docs/KICH_BAN_TEST_TONG.md](docs/KICH_BAN_TEST_TONG.md): kịch bản thử tay.
