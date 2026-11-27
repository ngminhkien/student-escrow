# Triển khai từng phần

Không gắn lịch theo tuần; chỉ chuyển phần khi gate của phần trước đã kiểm chứng. Repo code có gốc ở `student-escrow`; tài liệu ý tưởng/phân công tại `dvcntc` nằm ngoài repo. Thư mục `student-escrow/docs` chứa ghi chú triển khai và tài liệu demo, được commit cùng repo từ 28/11/2026.

| Phần | Phụ trách | Nội dung | Gate |
|---|---|---|---|
| 01 | TV2 + TV5 | Backend nền tảng, SQL, auth, Swagger | Build/test pass, readiness và smoke HTTP trên SQL thật |
| 02 | TV2 + TV4 | Liên kết ví có chữ ký/nonce, KYC mock | Chống replay, quyền hồ sơ/KYC, có PASS/REJECTED; tách xác minh on-chain chưa thực hiện |
| 03 | TV1 + TV5 | Contract local, KYC on-chain, vòng đời escrow | Test quyền/state/tiền/phí/dispute/timeout |
| 04 | TV2 + TV1 | Draft, file/hash, Nethereum worker | Event/checkpoint/restart/dedup/reorg đúng; không tin tx hash client |
| 05 | TV3 + TV2 | React, MetaMask, Admin/Arbiter | Một luồng thật end-to-end và xử lý sai ví/mạng |
| 06 | TV4 + TV2/TV3 | Analytics, Logistic Regression ML.NET | ML train/evaluate thực sự, API/UI, phân biệt nguồn và fallback |
| 07 | Cả nhóm + TV5 | Sepolia, integration/security/demo | Test toàn bộ, README tái lập, video và local dự phòng |

TV4 có thể chuẩn bị schema/dữ liệu AI từ sau khi chốt đặc tả; chưa ghép inference vào API khi nguồn dữ liệu chưa ổn.

## Phần 01

Đã viết: bốn lớp .NET 10, Swagger bearer auth, user repository/SQL, password hashing, JWT, validation/error response, rate limit, health và test scripts.

Kết quả thực tế: [01_VALIDATION.md](01_VALIDATION.md). Build không warning, 11 test pass, HTTP public/Swagger/validation/auth challenge/rate limit đã pass. **Phần 01 đạt gate:** người dùng chạy full smoke với SQL thật, readiness 200, register 201, duplicate 409, login/me 200. Kết quả SQL này do người dùng cung cấp; lần chạy agent trước đó gặp SSPI.

## Phần 02

Đã triển khai liên kết ví EOA bằng chữ ký Ethereum personal_sign (Nethereum), challenge ngẫu nhiên có hạn dùng và ràng buộc tài khoản/domain/chain, transaction tiêu thụ nonce cùng tạo liên kết, unique index chống trùng ví/tài khoản. Không có API thay/xóa ví ở giai đoạn này.

KYC dùng fixture DEMO, có VERIFIED/REJECTED, yêu cầu ví đã liên kết, cho nộp lại khi REJECTED, chống ghi đè đồng thời bằng SQL rowversion. Không upload giấy tờ thật, không OCR/face AI; VERIFIED trong SQL vẫn trả NOT_IMPLEMENTED on-chain và không cho tạo escrow. Mock chỉ bật ở Development.

Kiểm chứng agent: build 0 warning/error; **42/42 test pass**, gồm auth cũ, ví/KYC, HTTP pipeline với test repository, schema/index/rowversion và migration-model consistency. Swagger local và các endpoint chưa đăng nhập trả 401 đúng. EF đã sinh được script SQL idempotent, không có pending model changes.

**Gate phần 02 ĐÃ ĐẠT ngày 04/10/2026:** agent chạy backend ngoài sandbox sau khi được cấp quyền; SQL Windows authentication thành công, migration đã cập nhật, readiness 200. Cả `scripts/test-api.ps1` và `scripts/test-wallet-kyc.ps1` PASS, gồm persistence và hai request link/KYC đồng thời một thành công/một conflict. Build 0 warning/error, 42/42 test PASS. Trong sandbox vẫn gặp SSPI; kết quả ngoài sandbox xác nhận SQL thật, không dùng repository giả để thay thế. Xem [02_VALIDATION.md](02_VALIDATION.md).

## Phần 03

**Gate phần 03 ĐÃ ĐẠT ngày 04/10/2026.** Contract Solidity 0.8.28/Hardhat 3 local có KYC on-chain, create/deposit/deliver/confirm/refund/dispute/resolve/review-timeout, phí 1%, immutable terms hash và reference. 71/71 test PASS, coverage Escrow.sol 100% line/statement (không báo branch coverage). TypeScript check PASS, npm audit 0 vulnerabilities. Deploy và bốn luồng smoke qua RPC node local đều PASS, đối chiếu số dư riêng gas. ABI được xuất từ compiler, đặc tả và hướng dẫn trong blockchain/. Kết quả cuối cùng tại [03_VALIDATION.md](03_VALIDATION.md).

Phần 04–05 đã triển khai và kiểm chứng bên dưới. Phần 06 xem bên dưới, phần 07 chưa triển khai; tài khoản mới không mặc nhiên đã KYC và KYC mock vẫn không tự xác minh on-chain. Sepolia ở phần 07, chưa deploy testnet.

## Phần 04

**Gate local ĐÃ ĐẠT ngày 06/10/2026.** API draft bất biến với terms SHA-256/reference; file ZIP/evidence lưu trong SQL theo quyền/quota, lock transaction chống vượt quota đồng thời; Nethereum worker event journal/checkpoint/projection theo từng deployment. Phục hồi restart/dedup/reorg và phát hiện sai deployment; không tin tx hash hoặc trạng thái do client gửi.

64/64 .NET test PASS gồm 3 ca SQL thật; smoke API → blockchain → SQL PASS (upload thật, Completed, Refunded sau reorg, Disputed/Resolved 70:30, terms mismatch); restart API và verify persistence/dedup PASS. Auth/ví/KYC regression smoke PASS. Hướng dẫn được theo dõi Git: `backend/ORDERS.md`; chi tiết local tại `docs/04_VALIDATION.md`.

## Phần 05

Đã triển khai ngày 06/10/2026 theo yêu cầu frontend đơn giản trắng–đen. Có account/wallet/KYC, draft/order/file, mọi giao dịch vòng đời, Admin verification/KYC role và Arbiter split. Bảo vệ sai ví/mạng/deployment, receipt/pending/reject, hash download và role/deadline; có responsive 375 px.

Build PASS; 8 test logic PASS; browser E2E với API/SQL/Hardhat thật PASS cả Completed, Resolved 70/30, refund và review-timeout. Browser test dùng EIP-1193 mô phỏng extension; còn bước test tay popup MetaMask thật với người dùng. Backend hồi quy 64/64 SQL test PASS. Hướng dẫn chung `frontend/README.md`; bằng chứng local `docs/05_VALIDATION.md`. 

## Phần 06

Triển khai ngày 05/11/2026. Người dùng chốt: điểm rủi ro và thống kê chỉ Admin được xem; việc kế tiếp theo kế hoạch sàn giao dịch tại `../08_DINH_HUONG_SAN_GIAO_DICH.md` (các quyết định đã chốt; tiến độ ở mục 0 của tài liệu đó). `SdcaLogisticRegression` ML.NET 5.0.1 huấn luyện offline trên 2.772 đơn giả lập, baseline theo luật, `GET /api/orders/{id}/risk`, `GET /api/analytics/summary`, panel rủi ro ở chi tiết đơn, mục Thống kê cho Admin. Chi tiết tại `analytics/README.md`.

Kiểm chứng: 173/173 test .NET PASS gồm SQL thật trên database tạm; 33/33 unit frontend PASS; build không warning; `smoke:risk` PASS trên Hardhat, API và SQL thật; xem ảnh Chrome ở 1440 và 375 px không tràn ngang. Database tạm đã xóa, `StudentEscrowDb` không bị đụng.

Kết quả test: ROC-AUC mô hình 0,764, baseline 0,778; F1 ở ngưỡng validation 0,598 và 0,637. **Mô hình không tốt hơn baseline.** Không chỉnh tiếp vì tập test đã được xem.

Chưa làm: chạy lại bộ browser E2E đầy đủ; thử trên `StudentEscrowDb` (migration sẽ tự áp dụng khi API khởi động; block cũ có `Timestamp = 0`, nên chạy `scripts/demo-run.ps1`).

## Sàn giao dịch: chat (GĐ 0) và nạp tiền SePay (GĐ 1–2)

Chat theo đơn: commit `87f9df3`. Nạp tiền thật qua SePay và ngrok triển khai ngày 06/11/2026: mã nạp riêng trên mỗi yêu cầu, QR VietQR, webhook xác thực bằng API key, bảng `BankTransactions` chống trùng theo id của SePay, chỉ ghi có tự động khi khớp đúng số tiền, hàng chờ đối soát cho Admin, ETH gửi bằng worker nền. Cách chạy ở README, mục "Nạp tiền thật qua SePay".

Kiểm chứng: 205/205 test .NET PASS (SQL thật trên database tạm), 110/110 browser test với API giả lập, 33/33 unit, build PASS; API thật kiểm tra sai khóa, gửi lại, host ngrok và host lạ. Chưa thử với tiền thật và ngrok thật.

## Sàn giao dịch: rút tiền, đăng yêu cầu (GĐ 3–5)

Commit `25ed729` và `e56734c`: rút tiền với ví lưu ký và MetaMask qua tài khoản Kế toán, loại file, đăng yêu cầu và đề xuất, giao diện Sàn/Công việc/Ví, polling 1 giây, biên lai theo đơn. Chủ dự án đã thử tay ngày 09/11/2026; riêng SePay thật và ngrok chưa thử.

## Sàn giao dịch: đơn phát sinh song song (GĐ 6)

Một bên đề xuất đơn phát sinh ngay trong chat của đơn đã ký quỹ; khi bên kia đồng ý, hệ thống tạo `OrderDraft` mới cùng Buyer, Seller, Arbiter, loại sản phẩm, thời gian nghiệm thu và phiên bản điều khoản của đơn gốc (`ParentDraftId`), rồi đi luồng thường (tạo trên chain, Seller chấp nhận, Buyer ký quỹ). Tiền mỗi đơn độc lập, không sửa contract, không có "sửa điều khoản": trước ký quỹ muốn đổi thì hủy đơn và tạo đơn mới. Đơn phát sinh dùng chung phòng chat với đơn gốc; tối đa 3 đơn phát sinh, tính cả đề xuất đang chờ; đề xuất hết hạn tính lúc đọc. Migration `OrderAddenda` tự áp dụng khi API khởi động.

Kiểm chứng: test .NET (gồm `AddendumTests`) và browser test với API giả lập; build frontend đạt. Chưa có smoke trên chain thật và chủ dự án chưa thử tay.

## Quyết định phạm vi sau phần 03

Người dùng đã chọn ETH test và demo thuê landing page tĩnh. Một ZIP bàn giao <=50 MB; bằng chứng PNG/JPG/JPEG/PDF <=5 MB/file, <=5 file/đơn; tổng <=75 MB/đơn. MB = 1.000.000 byte. Ghi nguyên tắc ở README để đi cùng repo; chi tiết và các kịch bản chạy được/chưa triển khai tại [DEMO_SCOPE_AND_TEST_SCENARIOS.md](DEMO_SCOPE_AND_TEST_SCENARIOS.md). Đây là cập nhật đặc tả cho phần 04, không phải xác nhận đã có upload/storage hoặc worker. Smoke blockchain hiện dùng hash fixture, chưa upload file sản phẩm thật.
