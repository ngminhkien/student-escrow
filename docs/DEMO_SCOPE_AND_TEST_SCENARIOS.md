# StudentEscrow — Quy chuẩn demo và kịch bản test

Ngày ghi nhận: 04/10/2026. Bản code áp dụng: phần 01–03; blockchain Solidity 0.8.28/Hardhat 3.18.1. Người dùng đã chấp nhận phương án bên dưới. Tài liệu này chốt phạm vi và hướng dẫn tái lập; không ghi nhận một lượt chạy test mới.

## 1. Quy chuẩn đã chốt

| Hạng mục | Quy định |
|---|---|
| Tiền ký quỹ | ETH test; local trước, Sepolia ở phần 07. Chưa làm token ERC-20 riêng. |
| Dịch vụ demo | Thiết kế và lập trình một landing page tĩnh. |
| Nội dung mẫu | Giới thiệu, dịch vụ, bảng giá, liên hệ; kiểm tra hiển thị tại chiều rộng mẫu 375 px và 1440 px. |
| Gói bàn giao | Một ZIP chứa HTML/CSS/JavaScript, tài nguyên cần thiết, README hướng dẫn mở/chạy. Không kèm node_modules, .git, cache hoặc build không cần thiết. |
| Giới hạn sản phẩm | ZIP không rỗng, tối đa 50.000.000 byte (50 MB). |
| Bằng chứng | PNG/JPG/JPEG/PDF không rỗng; mỗi file <=5.000.000 byte, tối đa 5 file/đơn. |
| Tổng mỗi đơn | Tối đa 75.000.000 byte của file sản phẩm và bằng chứng. File tạm/phiên bản cũ phải được quản lý để không tạo chỗ lưu vô hạn ngoài quota. |
| Đơn vị | MB = 1.000.000 byte; đo nội dung file, không tính multipart overhead. Cần cấu hình trần HTTP đủ phần overhead nhưng vẫn giới hạn riêng từng file. |
| Không nằm trong sản phẩm thuê | Backend, database, hosting; nhóm vẫn phát triển backend nền tảng StudentEscrow. |
| Nghiệm thu | Buyer xem sản phẩm theo tiêu chí ghi trong đơn; Arbiter xét tranh chấp. Upload thành công và hash khớp không tự chứng minh chất lượng. |

Giới hạn và kiểm tra file đặt ở backend/storage phần 04. Không chỉ tin extension hoặc Content-Type; kiểm tra nội dung/định dạng phù hợp, kiểm tra quyền theo đơn, giới hạn khi stream và đặt tên lưu nội bộ. File lưu ngoài thư mục public và tải qua quyền của đơn. Server không tự giải nén/chạy ZIP. Quy định loại file không bảo đảm mọi nội dung đều an toàn; quản lý upload phải được kiểm thử riêng.

SHA-256 tính trên đúng byte file ZIP đã lưu. Một thay đổi byte làm digest khác; hash vẫn dài 32 byte bất kể dung lượng file. Phiên bản đã gắn với Delivered được giữ nguyên, không ghi đè. Contract hiện chỉ có một lần bàn giao từ Funded sang Delivered; quy trình nhiều vòng sửa/bàn giao chưa thuộc bản này.

Các tài liệu cũ tại thư mục cha chỉ ghi dịch vụ số/file và yêu cầu giới hạn loại/kích thước, chưa chốt các mức 50/5/75 MB. Quyết định cụ thể đã được thêm vào README repo và tài liệu này. Hai PDF giải thích trước vẫn là tài liệu nền tảng tại thời điểm tạo.

## 2. Phạm vi test hiện chạy được

| Bộ kiểm tra | Chạy được hiện tại | Bằng chứng cũ ngày 04/10/2026 |
|---|---|---|
| .NET test | Auth, wallet/KYC, HTTP test host, schema/model | 42/42 PASS |
| API/SQL smoke | Auth, chữ ký, KYC mock, persistence, concurrency | Cả hai script PASS trên SQL thật |
| Contract test | Quyền/state/tiền/deadline/KYC/reentrancy/revert | 71/71 PASS |
| Coverage contract | Dòng/câu lệnh Escrow.sol | 100% line/statement; không báo branch coverage |
| Local blockchain smoke | Admin verification + 4 luồng settlement qua RPC | PASS, đối chiếu balance và gas |
| Upload ZIP và quota | CHƯA TRIỂN KHAI | Không có kết quả PASS |
| Worker/UI/Sepolia | CHƯA TRIỂN KHAI | Không có kết quả PASS |

Smoke blockchain hiện tính SHA-256 từ chuỗi fixture `demo delivery bytes`, không đọc/upload ZIP. Điều này kiểm tra cơ chế ghi hash và luồng tiền; không kiểm chứng quy chuẩn sản phẩm vừa chốt.

## 3. Chuẩn bị và chạy backend hồi quy

Mở PowerShell tại thư mục gốc student-escrow. SQL instance .\MINHKIEN1 phải chạy; connection string và quyền Windows/SQL phải đúng cho StudentEscrowDb. Có thể cấu hình appsettings.Local.json theo README.

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\dotnet.ps1 `
  restore StudentEscrow.slnx
powershell -ExecutionPolicy Bypass -File .\scripts\dotnet.ps1 `
  build StudentEscrow.slnx --no-restore
powershell -ExecutionPolicy Bypass -File .\scripts\dotnet.ps1 `
  test StudentEscrow.slnx --no-build --no-restore
```

Terminal A, giữ API chạy:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\start-backend.ps1 -NoBuild
```

Terminal B, cũng tại repo:

```powershell
Invoke-RestMethod http://localhost:5180/api/health/ready
powershell -ExecutionPolicy Bypass -File .\scripts\test-api.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\test-wallet-kyc.ps1
```

Mong đợi: ready 200, 42 test PASS và cuối script có `API smoke checks passed`, `Wallet/KYC API smoke checks passed`. GET live 200 hoặc Swagger mở được không thay thế ready. -PublicOnly không kiểm chứng SQL. Hai request link hoặc KYC resubmit đồng thời phải đúng một thành công/một conflict.

Mỗi lần smoke giữ tài khoản test trong SQL; không reset DB. Ví ngẫu nhiên trong smoke SQL không giữ private key sau test, không gửi tiền vào đó. Nếu 429, chờ một phút. Nếu SSPI, kiểm tra ngữ cảnh Windows/quyền SQL; agent đã từng phải chạy backend ngoài sandbox với quyền được cấp. Đừng sửa test để bỏ qua ready 503.

## 4. Chuẩn bị và chạy blockchain mới nhất

Không cần backend/SQL cho bộ contract/local smoke. Từ repo:

```powershell
cd blockchain
npm.cmd ci
npm.cmd run build
npm.cmd run typecheck
npm.cmd test
npm.cmd run test:coverage
npm.cmd run export:abi
```

Mong đợi: 71 test PASS; typecheck PASS. Coverage HTML: blockchain/coverage/html/index.html. Khi chưa sửa contract, không cần chạy lặp coverage cho mọi lần demo.

Terminal C, từ repo vào blockchain và giữ node chạy:

```powershell
cd blockchain
npm.cmd run node
```

Terminal D, từ repo:

```powershell
cd blockchain
npm.cmd run deploy:local
npm.cmd run smoke:local
```

RPC http://127.0.0.1:8545, chain ID 31337. Deploy lấy năm tài khoản local riêng: Admin, Buyer, Seller, Arbiter, Platform. Lưu manifest deployment/local/latest.json; contract mới có cờ ví chưa verified. Smoke gọi Admin xác minh Buyer/Seller rồi chạy tuần tự bốn kịch bản dưới đây.

Mong đợi cuối: `Local blockchain smoke checks passed`. Script tăng thời gian local, không dùng chung node đang có người demo. Deploy/smoke dùng --no-compile: phải build trước. Node restart mất state tạm, phải deploy lại. Order ID tăng theo node hiện tại; chỉ lần smoke đầu của contract mới thường là 1..4.

## 5. TC-01 — Giao dịch hoàn thành

Chạy tự động trong `npm.cmd run smoke:local`, dòng `PASS complete`.

| Bước | Người gọi và hành động | Kết quả cần thấy |
|---|---|---|
| 1 | Admin: setWalletVerified cho Buyer và Seller | Cả hai cờ on-chain true. Không dựa vào KYC SQL. |
| 2 | Buyer: createOrder, amount 0.01 ETH, Seller/Arbiter đã chọn | Created; ghi reference, termsHash, deadline. |
| 3 | Buyer: deposit đúng 0.01 ETH | Funded; totalLockedWei tăng 0.01 ETH. |
| 4 | Seller: markDelivered với SHA-256 fixture khác 0 | Delivered; reviewDeadline = deliveredAt + 300 giây. |
| 5 | Buyer: confirmReceipt trong hạn phản hồi | Completed; phát Released; khoản khóa của đơn về 0. |

Kỳ vọng phân bổ: Buyer nhận lại 0; Seller net 0.0099 ETH; Platform 0.0001 ETH. Gas của các thao tác tính riêng. Vì Seller cũng gửi markDelivered, không so chênh lệch số dư thô với 0.0099 ETH; phải cộng lại gas mà Seller đã trả trong khoảng đo.

Ở bản có upload sau này, bước 4 sẽ gồm upload ZIP, backend kiểm tra/lưu/hash rồi Seller ký đúng digest đó. Hiện bước này chỉ có hash fixture, chưa có file landing page thật.

## 6. TC-02 — Tranh chấp chia Seller 70%, Buyer 30%

Chạy tự động trong local smoke, dòng `PASS split`.

| Bước | Người gọi và hành động | Kết quả cần thấy |
|---|---|---|
| 1 | Tạo/nạp 0.01 ETH, Seller bàn giao như TC-01 | Delivered. |
| 2 | Buyer: raiseDispute trong hạn phản hồi | Disputed; tiền vẫn khóa. |
| 3 | Arbiter của đơn: resolveDispute(orderId, 7000) | Resolved; phát Resolved; phân bổ theo bps. |

Buyer nhận 0.003 ETH; Seller gross 0.007 ETH, fee 0.00007 ETH, net 0.00693 ETH. Tổng refund + net + fee = 0.01 ETH. Arbiter trả gas cho resolveDispute; gas không trừ trong công thức phí 1%.

Contract tests còn kiểm tra: caller không phải Arbiter bị Unauthorized; share=10001 bị InvalidShare; khi Disputed không được refund/confirm/claim thường; share=0 hoàn hết Buyer nhưng trạng thái vẫn Resolved.

## 7. TC-03 và TC-04 — Hai timeout

### TC-03: Seller chưa giao, Buyer hoàn tiền

Chạy tự động trong local smoke, dòng `PASS refund`.

1. Buyer tạo đơn và nạp 0.01 ETH → Funded; không gọi markDelivered.
2. Script đặt timestamp block kế tiếp thành deliveryDeadline + 1 giây.
3. Buyer gọi refundIfExpired → Refunded, event Refunded.
4. Buyer nhận lại đủ 0.01 ETH; Seller/Platform nhận 0; phí nền tảng 0. Buyer vẫn trả gas giao dịch hoàn tiền.

Contract tests kiểm tra tại đúng deliveryDeadline: refund phải lỗi DeadlineNotPassed; sau hạn mới được hoàn. Đơn Created chưa nạp không được refund; đơn Delivered hoặc Disputed không được đi nhánh này.

### TC-04: Đã giao, Buyer không phản hồi

Chạy tự động trong local smoke, dòng `PASS review-timeout`.

1. Tạo/nạp/bàn giao → Delivered; reviewWindow trong smoke là 300 giây.
2. Không confirm và không dispute; script đặt timestamp block kế tiếp thành reviewDeadline + 1.
3. Seller gọi claimAfterReviewTimeout → Completed, event Released.
4. Seller net 0.0099 ETH; Platform 0.0001 ETH; Buyer nhận lại 0; khoản khóa của đơn về 0.

Contract tests kiểm tra đúng reviewDeadline chưa được claim; Buyer vẫn được confirm/dispute tại mốc đó. Sau mốc, Buyer confirm bị DeadlinePassed. Contract không tự gửi giao dịch khi hết giờ: script/Seller/Buyer phải gọi hàm.

## 8. TC-05 — Kiểm tra lỗi và bảo vệ tiền

Các ca dưới đây đã có trong `blockchain/test/Escrow.ts`, chạy bằng `npm.cmd test`. Smoke 4 luồng không thay thế bộ test này.

| Tình huống | Kỳ vọng chính |
|---|---|
| Chưa verified khi create/deposit | WalletNotVerified; không tạo/nạp thành công. |
| Caller không có KYC role | AccessControlUnauthorizedAccount. |
| Nạp thiếu/thừa hoặc 0 | IncorrectDeposit; tiền chưa khóa. |
| Seller khác gọi bàn giao; Buyer khác xác nhận | Unauthorized. |
| Bàn giao hash 0 | InvalidHash. |
| Reference trùng trong cùng Buyer | DuplicateReference; Buyer khác được dùng reference riêng cùng giá trị. |
| Refund/claim quá sớm | DeadlineNotPassed. |
| Giao/confirm/dispute quá muộn | DeadlinePassed. |
| Quyết toán hoặc nạp lại sau terminal state | InvalidState; không trả tiền hai lần. |
| Thu hồi KYC sau Funded | Vẫn được giao/confirm/refund/claim/dispute/resolve theo quyền và thời hạn. |
| Recipient Buyer/Seller/Platform từ chối ETH | Toàn bộ settlement revert: balance, state, totalLockedWei và event rollback. |
| Recipient gọi ngược deposit/claim | ReentrancyGuardReentrantCall, không thực hiện lồng. |
| Hai đơn cùng giữ tiền | Quyết toán một đơn không lấy phần khóa của đơn kia. |

Ngoài ra có rounding với số wei nhỏ, share 0/10000, 32 cặp amount/share sinh với seed cố định, unknown order ID, zero address và forced ETH. Coverage 100% dòng/câu lệnh không đồng nghĩa đã kiểm tra mọi input hoặc audit độc lập.

## 9. UAT phần 04 — Chưa chạy được, chưa có upload API

Đây là tiêu chí cần triển khai/test khi làm draft/file/hash và worker. Không đánh dấu PASS chỉ vì contract test hiện tại PASS.

| Mã | Dữ liệu/hành động | Kết quả yêu cầu |
|---|---|---|
| UP-01 | Seller upload ZIP hợp lệ, nhỏ hơn 50 MB | File được lưu; tính SHA-256 đúng byte; chưa tự đổi order sang Delivered. |
| UP-02 | ZIP hợp lệ đúng 50.000.000 byte | Chấp nhận nếu quota còn đủ. |
| UP-03 | ZIP 50.000.001 byte hoặc stream vượt trần | Từ chối; không giữ file dở hoặc thay phiên bản chính thức. |
| UP-04 | Rỗng, giả extension/MIME, định dạng không được phép | Từ chối rõ ràng; không tin chỉ tên file. |
| UP-05 | PNG/JPG/JPEG/PDF 5.000.000 byte và +1 byte | File đúng trần được nhận khi hợp lệ; vượt trần bị từ chối. |
| UP-06 | File bằng chứng thứ 6 hoặc vượt tổng quota | Từ chối; quota vẫn đúng khi hai request đồng thời. |
| UP-07 | Người ngoài đơn upload/download; Seller sai đơn | Không được truy cập; kiểm tra trên server, không chỉ ẩn nút UI. |
| UP-08 | Tải ZIP rồi tính SHA-256 lại | Khớp digest đã lưu và digest Delivered sau xác nhận chain. |
| UP-09 | Sửa/ghi đè file đã được gắn với Delivered | Bị chặn; giữ nguyên phiên bản đã nghiệm thu. |
| UP-10 | Upload nhiều lần hoặc upload bị hủy | Quota/file tạm được quản lý, không tích lũy vô hạn. |
| EV-01 | Upload xong nhưng ví hủy ký/revert markDelivered | Chain vẫn Funded; SQL không tự nhận Delivered. |
| EV-02 | Worker tắt lúc giao dịch thành công rồi bật lại | Đọc bù, cập nhật đúng state; không nhân đôi event/thống kê. |
| EV-03 | Client gửi tx hash sai mạng/contract hoặc tx thất bại | Không cập nhật trạng thái tài chính theo hash đó. |
| EV-04 | Replay log/restart/reorg | Checkpoint và projection khôi phục đúng, không giữ event bị thay thế. |

Tiêu chí chất lượng landing page do Buyer/Arbiter nghiệm thu: đủ bốn mục, nội dung theo đơn, hiển thị ở 375/1440 px, tài nguyên đi kèm, mở được theo README. Contract/backend không tự kết luận chất lượng chỉ từ hash, tên ZIP hoặc upload thành công.

## 10. Ghi kết quả một lượt test mới

Lưu ngày giờ, revision code, môi trường (local/SQL), phiên bản Node/.NET và deploymentId. Đánh dấu PASS/FAIL cho từng script/TC; lưu output và error thực tế. Khi dùng tài liệu này để test lại, không sao chép kết quả cũ như thể vừa chạy mới.

Kết thúc: dừng các process backend/node do bạn mở khi không còn dùng. Không xóa database hoặc reset node đang có người khác sử dụng. Mọi ca upload/worker hiện ghi CHƯA TRIỂN KHAI; quy chuẩn đã chốt nhưng chưa có triển khai phần 04.
