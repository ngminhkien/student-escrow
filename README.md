# StudentEscrow – Code trong một repo

`student-escrow` là thư mục gốc của repo code, có `.gitignore` riêng. Thao tác Git và push từ thư mục này, không từ thư mục cha `dvcntc`. Tài liệu ý tưởng/phân công ở thư mục cha không thuộc repo. Thư mục `docs/` bên trong chứa ghi chú kiểm chứng cục bộ và cũng được gitignore; README này giữ lại để hướng dẫn chạy code.

## Phần đang triển khai

**01 – Backend nền tảng đã đạt gate:** .NET 10, bốn lớp, SQL Server, migration, đăng ký/đăng nhập JWT, hồ sơ và Swagger.

**02 – Liên kết ví và KYC mock đã đạt gate (TV2 + TV4):** ví EOA ký challenge một lần, chống replay/hết hạn/chiếm ví; KYC có PASS/REJECTED và API chỉ xem hồ sơ của chính tài khoản. Ngày 04/10/2026, agent chạy backend ngoài sandbox và cả hai smoke script trên SQL thật đều PASS, gồm các request đồng thời và kiểm tra persistence. Trong sandbox vẫn gặp SSPI.

**03 – Blockchain local đã đạt gate (TV1 + TV5):** Solidity/Hardhat, xác minh ví on-chain bằng quyền Admin, đủ vòng đời ký quỹ ETH test, phí 1%, tranh chấp chia tỷ lệ và hai timeout. 71 test PASS; coverage Escrow.sol 100% dòng/câu lệnh. Deploy và bốn luồng smoke trên node local PASS, đối chiếu số dư/gas. ABI, đặc tả và hướng dẫn ở [blockchain/README.md](blockchain/README.md) và [blockchain/DESIGN.md](blockchain/DESIGN.md).

**04 – Draft/file/hash và Nethereum worker đã đạt gate local:** API tạo draft bất biến, lưu file theo quyền/quota, tính SHA-256; worker đọc contract local vào SQL với checkpoint, dedup, restart và phục hồi reorg. Ngày 06/10/2026: 64/64 test .NET PASS gồm SQL thật; smoke API/blockchain, restart và hồi quy auth/ví/KYC PASS. Hướng dẫn chạy, API, cấu hình và giới hạn ở [backend/ORDERS.md](backend/ORDERS.md).

**05 – Frontend React/TypeScript/MetaMask:** không gian làm việc tiếng Việt cho tài khoản/ví/KYC, draft/đơn/file, ký giao dịch, Admin xác minh/phân quyền KYC và Arbiter phân xử. Frontend được tổ chức theo tính năng, tách tầng gọi API, domain và hạ tầng ví. Hướng dẫn [chạy, cấu hình và kiểm tra phần 4–5](frontend/README.md). Ví MetaMask ký phía client; ví lưu ký do server ký (xem mục bên dưới). Kiểm chứng đầy đủ cần API/SQL/worker và Hardhat đã deploy; test mô phỏng EIP-1193 không thay thế thử popup MetaMask thật. Sepolia chưa triển khai.

**06 – Analytics và AI Risk Scoring:** điểm rủi ro 0–100 cho từng đơn bằng Logistic Regression ML.NET đã huấn luyện trên dữ liệu giả lập, có baseline theo luật làm phương án dự phòng; bảng thống kê cho Admin tách riêng dữ liệu chain và giả lập. Điểm rủi ro và bảng thống kê chỉ Admin được xem. Điểm chỉ để cảnh báo, không ảnh hưởng tới tiền hay trạng thái đơn. Trên tập test, mô hình **không tốt hơn** baseline. Quy trình, số liệu và hạn chế ở [analytics/README.md](analytics/README.md).

Ghi chú tiến độ và hướng dẫn Swagger chi tiết nằm trong `docs/` trên máy phát triển, không được push. Các bước chạy và kiểm tra API cần thiết nằm ngay trong README này.

Kết quả phần 01: build sạch, 11 test lúc hoàn thành phần này và HTTP public/Swagger chạy được. Người dùng đã chạy full smoke bằng PowerShell thường với SQL thật, tất cả ca PASS; **phần 01 đạt gate**. Sau phần 02, bộ test .NET có 42 test PASS. SQL ngoài sandbox được agent kiểm chứng lại ngày 04/10/2026; lỗi SSPI vẫn xảy ra trong sandbox. Kết quả chi tiết lưu cục bộ trong `docs/01_VALIDATION.md`, `docs/02_VALIDATION.md` và `docs/03_VALIDATION.md`.

## Ví lưu ký, số dư và tỷ giá VND

**Người dùng chọn khi đăng ký và không đổi được sau đó.** Mặc định là **Hệ thống giữ ví hộ**: server sinh private key, mã hóa rồi lưu vào SQL, và tự ký giao dịch khi người dùng bấm thao tác; số dư nằm trong sổ cái SQL. Lựa chọn còn lại là **Tự giữ ví bằng MetaMask**: người dùng liên kết ví bằng chữ ký, tự xác nhận giao dịch và trả gas; số dư là ETH của ví, không có sổ cái; nạp tiền qua cổng sẽ nhận ETH thẳng vào ví. Hai loại ví giao dịch được với nhau trong cùng một đơn. Admin dùng loại nào cũng quản trị được, vì quyền nằm ở role trên contract của ví đã liên kết. `CustodialWallet__ImportHardhatWallets` (mặc định tắt) chuyển mọi tài khoản đang liên kết ví Hardhat #0–#19 sang ví lưu ký mỗi khi API khởi động, nên chỉ bật khi chạy `smoke:custodial`. Tài khoản dùng ví MetaMask khác (server không có khóa) tiếp tục ký bằng MetaMask như cũ và không có số dư sổ cái. API vẫn nhận `useExternalWallet: true` khi đăng ký để dùng ví tự giữ.

**Tỷ giá cố định:** `1 ETH = 10.000 VND`, tức `1 VND = 10^14 wei`, nên đổi VND sang wei không bao giờ làm tròn. Đây là tỷ giá demo, không phải giá thị trường; chọn mức này để số ETH trên ví Hardhat (10.000 ETH mỗi tài khoản) đủ cho các khoản nạp thật nhỏ. Hằng số nằm ở `ExchangeRate.cs` và `frontend/src/domain/money.ts`; `rules.unit.ts` báo lỗi nếu hai bên lệch nhau. Xem qua `GET /api/wallets/exchange-rate`. Admin ghi có tối đa 10.000.000 ₫ (1.000 ETH) mỗi lần.

> **Điểm rủi ro v2 (GĐ 9):** mô hình đã huấn luyện lại với đặc trưng `AmountVnd` và khoảng tiền demo (`logistic-v2`, xem `analytics/README.md`). Danh sách "Đơn cần phân xử" của Admin có cột **Rủi ro** và bộ lọc mức rủi ro (`POST /api/orders/risk`, tối đa 100 đơn mỗi lần); trang đơn vẫn có điểm kèm lý do. Chỉ Admin xem và chỉ để tham khảo. Vì `demo-run` xoá lịch sử chain, các Seller mới thường ra mức Thấp hoặc "Tài khoản Seller mới".

Đổi tỷ giá làm số wei trong sổ cái cũ sai nghĩa; chạy `scripts/demo-run.ps1` một lần sau khi cập nhật.

**Khóa riêng:** AES-256-GCM, ciphertext gắn với UserId và địa chỉ ví nên chuyển dòng giữa các tài khoản sẽ không giải mã được. API không bao giờ trả khóa. Master key lấy từ `CustodialWallet__MasterKey` (base64 của 32 byte), hoặc ở Development tự tạo tại `.runtime/custodial-master.key` (đã gitignore). **Mất file này thì mọi ví đã tạo không ký được nữa, nên hãy sao lưu nó riêng, không commit.** Mức bảo vệ này đủ cho demo; hệ thống thật cần HSM/KMS. Ví lưu ký bị khóa ở Development và chain local vì ví nền tảng và ví import dùng mnemonic công khai của Hardhat.

**Số dư và blockchain:**

- Sổ cái là số dư của người dùng và tồn tại độc lập với chain. Mọi thay đổi đi kèm một dòng `LedgerEntries` có khóa chống ghi trùng.
- Ký quỹ trừ sổ cái trước, thiếu tiền thì không có gì lên chain. Giao dịch chắc chắn không thực thi thì hoàn lại. Worker ghi có khi đọc được `Released`/`Resolved`/`Refunded`, cùng transaction với checkpoint, và đảo lại nếu reorg.
- Mỗi khoản ghi có đều kèm ETH thật gửi vào ví lưu ký, nên ETH trên chain luôn lớn hơn hoặc bằng số dư sổ cái. Trước khi ký, ví nền tảng (Hardhat #0, cũng là ví Admin và ví nhận phí) cấp thêm phí gas nếu thiếu, nên số dư VND không bị gas làm lệch.
- Khởi động lại Hardhat làm mất ETH đang khóa. Khi deployment mới được đồng bộ lần đầu, các khoản ký quỹ chưa quyết toán của deployment cũ tự hoàn về Buyer.

**Nạp tiền:** người dùng tự nạp ở **Tài khoản & ví** qua cổng giả lập (xem mục bên dưới). Admin vẫn ghi có thủ công được ở mục **Quản trị** (`POST /api/admin/wallets/credits`). Tài khoản mới và tài khoản import bắt đầu từ 0 ₫. Quyền Admin ở API kiểm tra role trên contract của chính ví người gọi, không dựa vào email.

**Sau khi cập nhật:** contract đã đổi nên phải khởi động lại Hardhat và deploy lại, rồi Admin xác minh lại Buyer/Seller. Migration chạy tự động khi API khởi động ở Development.

```powershell
cd blockchain; npm run node              # terminal 1
cd blockchain; npm run deploy:local      # terminal 2, sau đó chạy API và frontend
npm run smoke:custodial                  # chỉ chạy với API trỏ vào database thử nghiệm
```

`smoke:mixed` kiểm tra Admin dùng MetaMask và đơn giữa hai loại ví; chạy với API tắt import, trên database thử nghiệm mới. `smoke:custodial` cần `CustodialWallet__ImportHardhatWallets=true` và một tài khoản đang giữ ví Hardhat #0 (`ESCROW_ADMIN_EMAIL`, `ESCROW_ADMIN_PASSWORD`) và sẽ deploy một contract mới ở cuối.

## Chạy demo: mỗi lần là một chain mới

```powershell
.\scripts\demo-run.ps1            # lần đầu
.\scripts\demo-run.ps1 -Restart   # tắt node, API, frontend đang chạy rồi chạy lại
```

Script dừng lại nếu cổng 8545, 5180 hoặc 5173 đang bận, và không xóa gì nếu deploy lỗi. Theo thứ tự, nó làm:

1. Bật Hardhat node mới và deploy contract. Ví #0 là Admin, ví nhận phí và ví nền tảng cấp ETH.
2. Sao lưu DB vào thư mục Backup của SQL Server (`<tên DB>_before_demo_run.bak`, ghi đè bản trước), rồi xóa dữ liệu không còn đúng với chain: đơn hàng và file đơn hàng, yêu cầu nạp, lịch sử sổ cái, bản sao block, sự kiện, Arbiter và deployment. Số dư sổ cái về 0. Mọi tài khoản cũng bị xóa (kèm ví, khóa ví lưu ký, hồ sơ và ảnh eKYC), trừ tài khoản Admin đang liên kết ví Hardhat #0; ngưỡng eKYC Admin đã lưu được giữ. Mỗi lần demo bắt đầu lại từ đăng ký.
3. Đưa ETH của ví #1 đến #19 về 0, và xác minh lại ví Admin nếu Admin có KYC `VERIFIED`.
4. Bật API và frontend.

Cửa sổ Hardhat node và API chỉ giữ màn hình cuối, nên log đầy đủ còn ghi vào `.artifacts\logs\node.log` và `.artifacts\logs\api.log`.

Cửa sổ Hardhat node và API chỉ giữ màn hình cuối, nên log đầy đủ còn ghi vào `.artifacts\logs
ode.log` và `.artifacts\logspi.log`.

**Được giữ:** tài khoản, liên kết ví, khóa ví lưu ký, hồ sơ KYC. **Arbiter:** script đặt ví Admin #0 làm Arbiter mặc định; Admin phân xử ở mục **Phân xử**. Admin cũng là ví nhận phí 1% trên phần Seller được nhận, nên đây là lựa chọn cho demo, không phải mô hình trung lập. **Không tự làm:** xác minh tài khoản chưa có KYC `VERIFIED`. KYC đạt giữa chừng chỉ được tự xác minh từ lần chạy sau.

Trước khi demo, xóa dữ liệu hoạt động của từng tài khoản trong MetaMask (Settings → Advanced) vì chain đã mới. Mục **Blockchain** trong ứng dụng đọc thẳng từ node: mỗi giao dịch có một biên lai tại `/?tx=<mã giao dịch>`, ai có link đều xem được mà không cần tài khoản; danh sách biên lai và các block được phân trang; Admin có thêm phần đối chiếu SQL với chain. Link chỉ mở được ở nơi truy cập được ứng dụng và hết hiệu lực khi chain được chạy lại từ đầu. Đây vẫn là một node do bạn điều khiển, nên nó cho thấy dữ liệu minh bạch thế nào chứ chưa chống được chủ node.

## Nạp tiền qua cổng giả lập

Luồng giống một cổng thật, chỉ khác là người dùng tự chọn kết quả và **không có tiền thật nào được chuyển**:

1. `POST /api/wallets/deposits` tạo yêu cầu `Pending` (1.000 ₫ đến 500.000 ₫, hết hạn sau 15 phút, tối đa 5 yêu cầu đang mở mỗi tài khoản). Tài khoản ví tự giữ phải liên kết ví trên mạng local trước. Gửi lại cùng `reference` không tạo yêu cầu thứ hai.
2. `POST /api/wallets/deposits/{id}/mock-payment` đóng vai trang thanh toán của cổng: ký kết quả `Succeeded` hoặc `Failed` rồi đưa vào đúng đường xử lý webhook. `POST .../cancel` hủy yêu cầu.
3. `POST /api/payments/webhook` là đường duy nhất biến yêu cầu thành tiền. Webhook phải có chữ ký HMAC-SHA256 của `depositId|amountVnd|status|gatewayTransactionId|timestamp` và lệch giờ không quá 5 phút, nếu không sẽ bị từ chối với 401. Số tiền phải khớp yêu cầu. Thành công thì ví lưu ký được ghi một dòng `GatewayDeposit` vào sổ cái trong cùng transaction. Sau khi commit, cả hai loại ví đều được ví nền tảng (Hardhat #0) gửi ETH thật theo tỷ giá cố định.

**Không trả tiền hai lần:** sổ cái dùng khóa `deposit:{id}`, nên webhook gửi lại hoặc gửi đồng thời chỉ ghi có một lần. Yêu cầu đã kết thúc thì không đổi trạng thái nữa. Hết hạn được tính theo thời điểm cổng báo đã thanh toán, nên khoản trả đúng hạn vẫn được ghi nhận dù webhook đến muộn.

**Gửi ETH vào ví:** địa chỉ nhận được chốt lúc tạo yêu cầu. Trạng thái gửi (`payoutStatus`) đi từ `Queued` sang `Sending` và được lưu trước khi phát giao dịch, rồi thành `Sent` kèm mã giao dịch. Nếu chắc chắn giao dịch chưa thực hiện, trạng thái quay về `Queued` và người dùng bấm **Gửi lại ETH** (`POST .../{id}/payout`). Nếu chưa rõ kết quả, trạng thái giữ ở `Sending` và không tự gửi lại để tránh trả hai lần; cần đối chiếu với chain bằng tay. Mã giao dịch được lưu vào yêu cầu nạp và dòng sổ cái.

**Bật và tắt:** `Payments__MockEnabled` đang bật trong `appsettings.Development.json`. API từ chối khởi động nếu bật ở môi trường khác Development, vì cổng này tạo số dư mà không có tiền vào. Khóa ký lấy từ `Payments__WebhookSecret` (base64, tối thiểu 32 byte); Development tự tạo `.runtime/payment-webhook.key` nếu chưa đặt. Thư mục này không được commit.

**Tiền thật:** dùng SePay (mục dưới). Hai cổng không bật cùng lúc.

**Giới hạn tần suất:** các lệnh đọc số dư, ví, KYC và lịch sử nạp dùng giới hạn `orders` (240/phút); lệnh ghi dùng `wallet-kyc` (30/phút); webhook 120/phút theo IP.

## Nạp tiền thật qua SePay

Người dùng chuyển khoản từ app ngân hàng của mình. SePay theo dõi tài khoản nhận và gọi webhook về API qua ngrok; API chạy local, chỉ đường webhook được mở ra ngoài.

1. `POST /api/wallets/deposits` (như trên) tạo yêu cầu với gateway `sepay` và một **mã nạp** riêng, ví dụ `SEK7M2QX9P` (tiền tố `Sepay:CodePrefix` + 8 ký tự, không có 0/O/1/I). Phản hồi có `payment`: ngân hàng, số tài khoản, chủ tài khoản, mã nạp và link QR VietQR đã điền sẵn số tiền và nội dung. Giao diện hiện QR, đếm ngược 15 phút và tự hỏi lại mỗi 3 giây.
2. `POST /api/payments/sepay/webhook` nhận báo có. Chỉ chấp nhận đúng header `Authorization: Apikey <Sepay:ApiKey>` (so sánh thời gian cố định), sai thì 401. Mọi giao dịch đọc được đều lưu vào bảng `BankTransactions` và trả `{"success": true}`, kể cả khi không khớp, vì tiền đã thật sự vào tài khoản.
3. Khớp tự động khi: là tiền vào, nội dung có đúng một mã nạp tồn tại (tìm cả khi ngân hàng chèn thêm chữ hoặc đổi hoa thường), yêu cầu còn `Pending`, chưa quá hạn quá `Sepay:LateMinutes` phút (mặc định 10) và **số tiền khớp chính xác**. Khi đó sổ cái được ghi có trong cùng transaction với dòng `BankTransactions`; ETH được `DepositPayoutWorker` gửi sau đó vài giây, nên webhook luôn trả lời nhanh.
4. Không khớp (sai số tiền, thiếu mã, mã lạ, yêu cầu đã hủy hoặc hết hạn) thì giao dịch ở trạng thái `Unmatched` và hiện trong mục **Đối soát chuyển khoản** của trang Kế toán. Kế toán chọn ghi có số tiền thực nhận cho một tài khoản theo email (tạo yêu cầu `sepay-manual`), hoặc đóng lại kèm ghi chú sau khi đã hoàn tiền qua ngân hàng; Admin chỉ xem. API: `GET /api/accounting/bank-transactions?status=Unmatched`, `POST /api/accounting/bank-transactions/{id}/resolve`.

**Không trả hai lần:** `SepayId` là unique và được khóa trong lúc xử lý, nên SePay gửi lại (tối đa 8 lần) hay gửi đồng thời chỉ tạo một dòng. Mỗi yêu cầu chỉ thành công một lần; khoản tiền thứ hai cùng mã sẽ thành `Unmatched`. Cổng giả lập không thể chốt yêu cầu `sepay`.

**Cấu hình** (đặt trong `backend/StudentEscrow.API/appsettings.Local.json`, tệp này không được commit; mẫu ở `appsettings.Local.example.json`):

- `Payments:MockEnabled` = `false`. API không khởi động nếu bật cả hai cổng, vì tiền giả lập có thể bị rút ra như tiền thật.
- `Sepay:Enabled`, `ApiKey` (tối thiểu 16 ký tự, trùng với khóa đặt ở webhook trên SePay), `BankCode` (mã VietQR, ví dụ `MB`), `BankName`, `AccountNumber`, `AccountName`.
- `Sepay:PublicHost` là domain ngrok. API thêm nó vào `AllowedHosts`; thiếu thì request từ ngrok bị trả 400.

**Chạy khi demo:**

1. Chạy backend như thường (`scripts/start-backend.ps1`).
2. `.\scripts\start-ngrok.ps1 -Url <domain>.ngrok-free.app` (thêm `-Ngrok <đường dẫn ngrok.exe>` nếu ngrok chưa có trong PATH). Script dùng `scripts/ngrok-policy.yml`: ngrok trả 404 cho mọi đường khác `POST /api/payments/sepay/webhook`, nên trang đăng nhập và API quản trị không lộ ra Internet.
3. Trên SePay, đặt webhook về `https://<domain>.ngrok-free.app/api/payments/sepay/webhook`, kiểu xác thực API Key, sự kiện tiền vào.
4. Tạo yêu cầu nạp nhỏ (10.000 ₫) và chuyển khoản thật bằng QR.

## Rút tiền và tài khoản Kế toán

Tài khoản **Kế toán** là tài khoản duy nhất xử lý tiền thật: chuyển khoản cho yêu cầu rút và đối soát tiền về chưa khớp. Admin vẫn là Arbiter và chỉ **xem** các hàng chờ này. Kế toán được nhận diện bằng `Roles:AccountantEmail` (Development: `accountantAdmin@gmail.com`); đăng ký tài khoản đó bằng ví lưu ký sau mỗi lần chạy `demo-run` (script xóa mọi tài khoản trừ Admin). Kế toán không rút tiền về ngân hàng và không tham gia đơn hàng thông thường. Giao diện hỏi `GET /api/accounting/role` để mở tab **Kế toán**.

**Người dùng ví lưu ký rút tiền** ở trang Tài khoản & ví (`POST /api/wallets/withdrawals`): số tiền từ 10.000 ₫ đến 5.000.000 ₫, tên ngân hàng, số tài khoản (6–20 chữ số), tên chủ tài khoản; cần KYC `VERIFIED`; tối đa 3 yêu cầu đang chờ.

1. Tạo yêu cầu thì **trừ số dư ngay** (dòng sổ cái `Withdrawal`) trong cùng transaction, dưới khóa sổ cái của người dùng, nên rút đồng thời hay vừa rút vừa ký quỹ cũng không vượt số dư. Gửi lại cùng `reference` không trừ lần hai.
2. Kế toán chuyển khoản bằng app ngân hàng của nền tảng, rồi nhập mã giao dịch: `POST /api/accounting/withdrawals/{id}/pay` → `Paid`.
3. Hoặc từ chối kèm lý do (`/reject`), hoặc người dùng tự hủy khi còn `Pending` (`POST /api/wallets/withdrawals/{id}/cancel`): số tiền về lại số dư (dòng `WithdrawalReturn`). Thanh toán, từ chối và hủy cùng lúc thì chỉ một thao tác thành công.
4. Không có ETH nào di chuyển khi rút: ví lưu ký giữ nguyên ETH, và `FundAsync` chỉ cấp thêm khi thiếu.

**Người dùng ví MetaMask rút tiền** bằng cùng form và cùng endpoint, nhưng không có sổ cái để trừ: yêu cầu rút là một **đơn ký quỹ bán ETH cho Kế toán** (Buyer là người dùng, Seller là ví lưu ký của Kế toán, Arbiter là Arbiter được duyệt, thường là Admin). Số tiền theo bội số 100 ₫, cần đồng ý điều khoản giao dịch hiện hành; giao diện chỉ cho bán tối đa số dư ví trừ 0,01 ETH để trả gas.

1. Tạo yêu cầu thì API lưu dòng `WithdrawalRequests` kèm `DraftId` và một bản nháp đơn (`OrderDraft.IsWithdrawal`). Hạn chuyển khoản và hạn xác nhận đều là **15 phút** (`WithdrawalLimits.WalletWindowSeconds`), tính theo thời gian chain.
2. Người dùng ký `createOrder` trong MetaMask; giao diện gọi `POST /api/wallets/withdrawals/{id}/accept` để khóa của Kế toán ký `acceptOrder`.
3. Người dùng ký `deposit` để khóa ETH vào contract.
4. Kế toán chuyển khoản rồi nhập mã giao dịch ở hàng chờ rút như ví lưu ký; chỉ nhập được khi ETH đã khóa (`WITHDRAWAL_NOT_FUNDED`). Backend ký `markDelivered` với hash SHA-256 của mã giao dịch, nên người dùng đối chiếu được trên chain.
5. Người dùng ký `confirmReceipt`: ETH về ví Kế toán (99%, phí 1% về nền tảng). Chưa nhận được tiền thì mở tranh chấp; Admin phân xử ở trang Đơn hàng (đơn rút chỉ hiện ở đó cho Arbiter). Người dùng không xác nhận trong hạn thì Kế toán bấm **Nhận ETH sau hạn**.
6. Kế toán không chuyển trong hạn thì người dùng ký `refundIfExpired` lấy lại ETH. Kế toán từ chối trước khi ETH khóa thì backend hủy đơn trên chain. Dòng rút tự chuyển sang `Cancelled` khi đơn bị hủy hoặc hoàn trên chain.

Đơn rút không hiện trong danh sách đơn của người dùng, không tính vào Thống kê và không chấm điểm rủi ro. Gas đo được trên Hardhat local cho 3 lần ký là khoảng 0,0004 ETH (≈ 4 ₫).

**Đối soát** (`GET /api/accounting/reconciliation`, Kế toán và Admin xem được): *tiền ngân hàng đang giữ* = tiền vào qua SePay − phần bán ETH cho ví MetaMask − đã chuyển cho người rút; *nợ người dùng* = số dư sổ cái + đang ký quỹ + rút đang chờ. Chênh lệch giữa hai số phải bằng ghi có không qua ngân hàng (Admin, cổng giả lập; tính âm) cộng phần rời sổ cái qua đơn (phí 1%, tiền trả cho ví MetaMask). Rút bằng ví MetaMask và số dư của Kế toán (ETH đã mua) hiện riêng, không tính vào hai vế vì không ai bị nợ. Dòng **Chưa giải thích được** phải là 0; khác 0 nghĩa là có lỗi hoặc có giao dịch xử lý ngoài app. Tiền về còn `Unmatched` hiện riêng, chưa tính vào bảng.

`npm run smoke:withdrawal` (trong `blockchain/`) kiểm tra luồng này qua HTTP với API đang chạy cổng giả lập; tự đăng ký tài khoản Kế toán nếu chưa có. `npm run smoke:wallet-withdrawal` chạy luồng MetaMask trên chain thật (một vòng đủ, từ chối trước khi khóa ETH, hủy, quá hạn lấy lại ETH); cần chain mới không chạy `demo:seed` và database tạm, vì smoke liên kết ví Hardhat #0 và #7.

## Thỏa thuận giao dịch: Seller chấp nhận, Arbiter do nền tảng quản lý

**Luồng mới:** Buyer lưu bản nháp → Buyer tạo đơn trên chain → **Seller đọc và chấp nhận** → Buyer ký quỹ → các bước còn lại như cũ. Contract chặn `deposit` cho đến khi có `acceptOrder`, nên Buyer không thể khóa tiền vào một thỏa thuận Seller chưa đồng ý. Trước khi ký quỹ, Buyer hoặc Seller có thể hủy đơn (`cancelOrder`, trạng thái `Cancelled`); không có tiền nào bị giữ.

**Tìm đối tác theo email:** form tạo đơn nhận email Seller thay vì địa chỉ ví (`POST /api/orders/party-lookup`, khớp đúng email, cần đăng nhập, có rate limit). Kết quả chỉ trả tên, email đã che và địa chỉ ví để Buyer đối chiếu trước khi lưu. Hai bên thấy nhau theo tên và email che trong chi tiết đơn.

**Trò chuyện trong đơn:** Buyer và Seller trao đổi ngay trong đơn. Arbiter chỉ đọc và trả lời khi có tranh chấp, đơn kết thúc thì chỉ còn đọc, và không có chức năng sửa hoặc xóa tin. Xem `backend/ORDERS.md`.

**Danh sách Arbiter:** Buyer chỉ chọn được Arbiter trong `approvedArbiters` trên contract. Admin thêm hoặc gỡ ở mục **Quản trị** (cần `DEFAULT_ADMIN_ROLE`; riêng `KYC_ADMIN_ROLE` không đủ). Worker đồng bộ danh sách vào bảng `ChainArbiter` để API liệt kê. Gỡ một Arbiter thì các đơn chưa ký quỹ của họ không chấp nhận hay ký quỹ được nữa, và họ mất quyền phân xử ngay; tranh chấp đang mở sẽ được giải quyết bằng cơ chế chia đôi sau 30 ngày nếu không thêm lại họ. Workspace Admin không có mục Đơn hàng nên không phân xử được; hãy chọn một tài khoản thường làm Arbiter.

**Điều khoản soạn sẵn:** nội dung nằm ở `StandardTerms.cs`, có phiên bản, và không được sửa sau khi đã phát hành (thêm phiên bản mới thay vì sửa). Mã hash của nội dung được đưa vào `termsJson`, nên `termsHash` trên chain gắn với đúng văn bản đó; giao diện băm lại văn bản trước khi cho Seller đồng ý. Đồng ý được ghi nhận ở hai nơi: Buyer tích ô khi lưu nháp (API lưu `BuyerAcceptedTermsAt`, từ chối nếu phiên bản không khớp), Seller tích ô rồi ký `acceptOrder` (sự kiện `OrderAccepted` trên chain). Văn bản này là mẫu cho bản demo, chưa được rà soát pháp lý.

**Sau khi cập nhật:** contract đã đổi nên phải deploy lại, rồi Admin xác minh lại ví và thêm ít nhất một Arbiter. Nếu chưa có Arbiter, form tạo đơn sẽ báo và không cho lưu.

## Hợp đồng phần mềm (GĐ 11)

Bản demo, không phải văn bản pháp lý. Không sửa contract: số tiền và hạn giao vẫn theo blockchain. Điều khoản chuẩn `2026-12-v4` thêm mục 11–15; đơn cũ giữ phiên bản đã đồng ý.

- **Điều khoản phần mềm** (`termsJson` version 4): form tạo đơn có quyền với sản phẩm (chuyển quyền sở hữu hoặc cấp quyền sử dụng), số lần yêu cầu sửa (0–5, mặc định 2), số ngày hỗ trợ, danh sách bàn giao. Đơn từ Sàn và đơn phát sinh dùng mặc định hoặc kế thừa đơn gốc.
- **Phụ lục điều chỉnh:** khi đơn `Funded`, Buyer hoặc Seller đề xuất trong chat (tiêu đề, nội dung). Bên kia đồng ý trong 24 giờ. Phụ lục đã đồng ý có số thứ tự và hash SHA-256 nối với `termsHash` của đơn hoặc hash phụ lục trước; mỗi đơn một phụ lục chờ, tối đa 10.
- **Bản xem trước:** khi đơn `Funded`, Seller gửi ảnh hoặc PDF (5 MB, file loại `preview`) kèm ghi chú. Buyer bấm "Đạt" hoặc "Yêu cầu sửa"; hết số lần yêu cầu sửa thì chỉ còn "Đạt". Không thay cho bàn giao trên chain.
- **Hợp đồng tổng hợp:** nút "Xem hợp đồng tổng hợp" trong chi tiết đơn (Buyer, Seller, Arbiter): đơn gốc, các đơn liên kết, phụ lục kèm hash, bản xem trước. "In / Lưu PDF" dùng lệnh in của trình duyệt.
- **Giữ lại bảo hành 10%:** tick khi tạo đơn (tổng tiền là bội số của 1.000 ₫). Tạo hai đơn: đơn chính 90% và đơn bảo hành 10% (nhãn "Bảo hành của đơn #…"), ký quỹ từng đơn như thường. Khi đơn chính `Completed`, Seller bấm "Bắt đầu bảo hành" (gắn sản phẩm của đơn chính) rồi xác nhận bàn giao. Thời gian nghiệm thu của đơn bảo hành là 14 ngày, hoặc 14 phút nếu thời gian phản hồi của đơn chính dưới 1 ngày (đơn demo). Buyer tranh chấp trong thời gian đó nếu lỗi không được sửa; hết hạn Seller nhận phần giữ lại. Seller không bắt đầu trước hạn giao của đơn bảo hành (hạn đơn chính + thời gian phản hồi + 7 ngày, đơn demo + 1 ngày) thì Buyer hoàn được 10%.
- **Chia mốc:** "Thêm mốc" (tối đa 3 mốc). Nội dung, tiền, hạn ở phần chính là mốc 1; mỗi mốc là một đơn riêng (nhãn "Mốc n của đơn #…"), hạn mốc sau muộn hơn mốc trước. Không dùng cùng với giữ lại bảo hành.
- Đơn liên kết (phát sinh, mốc, bảo hành) dùng chung phòng chat với đơn đầu tiên; giới hạn 3 đơn phát sinh chỉ đếm đơn phát sinh.
- API: `GET /api/orders/{id}/contract`, `POST {id}/amendments`, `{id}/amendments/{aid}/decision`, `{id}/previews`, `{id}/previews/{pid}/decision`, `{id}/warranty/start`. Bảng `ContractAmendment`, `PreviewRound`, cột mới của `OrderDraft` (migration `SoftwareContract`); `demo-run` xoá cả hai bảng.

## AI (GĐ 13, Google Gemini gói miễn phí)

Ba tính năng, đều chỉ là gợi ý; AI không đổi tiền, trạng thái đơn hay phán quyết:

1. **Gợi ý tiêu chí nghiệm thu**: nút "Gợi ý tiêu chí bằng AI" trên form đăng yêu cầu và form tạo đơn. Kết quả điền vào ô tiêu chí, người dùng sửa rồi mới gửi.
2. **Tóm tắt tranh chấp**: trong Hồ sơ tranh chấp, chỉ Arbiter của đơn (Admin). Tóm tắt trung lập, ý của từng bên, đối chiếu tiêu chí và câu nên hỏi thêm; không đề xuất tỷ lệ chia tiền. Kết quả được dùng lại đến khi có tin nhắn mới (nút "Tóm tắt lại" gọi lại).
3. **Kiểm duyệt yêu cầu**: tab Quản trị của Admin, "Kiểm tra bằng AI" đọc tối đa 20 yêu cầu đang mở và đánh dấu bài nghi vi phạm (thi hộ, bản quyền, crack, mã độc, giao dịch ngoài sàn, dữ liệu cá nhân). Admin bấm "Ẩn yêu cầu này": yêu cầu chuyển sang `Hidden`, rời khỏi Sàn, các đề xuất đang chờ bị đóng.

**Bật:** trong `backend/StudentEscrow.API/appsettings.Local.json` (không commit), dán khoá lấy ở Google AI Studio:

```json
"Ai": { "Enabled": true, "ApiKey": "<khoá Gemini>", "Model": "gemini-flash-latest" }
```

Thiếu khoá hoặc còn chữ `REPLACE_LOCALLY` thì các nút AI tự ẩn, app chạy bình thường. Hết hạn mức miễn phí thì báo "Đã hết hạn mức", mất mạng thì báo không kết nối được. Mỗi người tối đa 10 lần gọi AI mỗi phút.

**Không gửi thông tin người dùng cho Google** (gói miễn phí có thể dùng nội dung để cải thiện sản phẩm và người của Google có thể đọc). Mọi nội dung đi qua `PrivacyFilter` (`backend/StudentEscrow.Application/Ai/PrivacyFilter.cs`) trước khi gửi:

- Họ tên (tài khoản và eKYC) và email của các bên được thay bằng vai trò: Buyer, Seller, Arbiter, Người đăng.
- Email, số điện thoại, số CCCD, MSSV, số tài khoản, mã ví hoặc hash, liên kết (kể cả Zalo, Facebook), tên tài khoản mạng xã hội `@...` được thay bằng nhãn như `[email]`, `[số điện thoại]`.
- Không gửi ảnh CCCD, khuôn mặt, nội dung tệp, số dư, địa chỉ ví hay mã đơn. Tên tệp được lọc như văn bản.
- Nội dung người dùng được đặt trong thẻ dữ liệu, và AI được dặn không làm theo chỉ dẫn nằm trong đó.

Giới hạn: bộ lọc nhận diện tên của người dùng trong app, không nhận ra tên người ngoài được nhắc trong văn bản. Khoá API gửi trong header, không nằm trong URL; nội dung gửi và trả về không ghi log.

## Sàn giao dịch: đăng yêu cầu và đề xuất

Ngoài cách tạo đơn trực tiếp bằng email Seller, Buyer có thể đăng yêu cầu ở tab **Sàn** (tiêu đề, mô tả, tiêu chí nghiệm thu, loại sản phẩm, ngân sách tham khảo, thời gian giao và nghiệm thu). Seller có KYC `VERIFIED` gửi đề xuất gồm giá, thời gian và lời nhắn; được sửa hoặc rút khi chưa được chọn. Tab **Công việc** liệt kê yêu cầu mình đăng và đề xuất mình gửi.

- Chỉ Buyer và Seller gửi đề xuất thấy giá, thời gian, lời nhắn; Seller khác chỉ thấy số lượng đề xuất.
- Giá và ngân sách từ 1.000 ₫ đến 10.000.000 ₫, bội số của 100 ₫. Ngân sách chỉ để tham khảo: đề xuất vượt ngân sách được đánh dấu, không bị chặn.
- Thời gian tính theo ngày. `Jobs:AllowMinutes = true` (Development) cho chọn thêm đơn vị phút để thử. Yêu cầu nhận đề xuất trong `Jobs:OpenMinutes` (mặc định 7 ngày, Development 30 phút), hết hạn thì tự đóng ở lần đọc kế tiếp.
- Buyer chọn một đề xuất sau khi đồng ý điều khoản hiện hành: hệ thống tạo bản nháp đơn với giá và thời gian của đề xuất, Arbiter là Arbiter được duyệt (Admin), hạn giao tính từ lúc chọn theo thời gian chain. Các đề xuất khác chuyển sang "Không được chọn". Nếu Seller vừa sửa đề xuất, API trả `OFFER_CHANGED` để Buyer xem lại. Từ đây dùng nguyên luồng ký quỹ.
- **Hồ sơ Seller** (GĐ 8): trên mỗi đề xuất, Buyer bấm "Xem hồ sơ Seller" để xem đã xác minh danh tính chưa, ngày tham gia, số đơn hoàn thành, đang làm, tranh chấp, hoàn tiền, tỷ lệ hoàn thành (hoàn thành ÷ đơn đã kết thúc có tiền) và vài đơn gần đây (loại dịch vụ, trạng thái, số tiền; không có nội dung đơn). Số liệu lấy từ trạng thái trên chain hiện tại, không tính đơn rút tiền, nên về 0 sau mỗi `demo-run`. Chỉ Buyer của yêu cầu xem được (`GET /api/jobs/{id}/offers/{offerId}/seller`). Không phải điểm rủi ro (vẫn chỉ Admin).
- Admin (Arbiter) và Kế toán không đăng yêu cầu, không gửi đề xuất, và không có tab Sàn, Công việc, Ví.
- API: `/api/jobs` (tìm kiếm, `mine`, `offers`, `settings`, `{id}`, `{id}/close`, `PUT {id}/offer`, `{id}/offer/withdraw`, `{id}/offers/{offerId}/accept`). Bảng `JobPost`, `JobOffer` (migration `JobPosts`); `demo-run` xóa cả hai.

Giao diện người dùng: **Sàn**, **Công việc**, **Đơn hàng**, **Ví** (nạp, rút, lịch sử số dư, tách khỏi Tài khoản), **Blockchain**, **Tài khoản** (hồ sơ, KYC, ví liên kết). Trang đơn chia ba vùng: tiến trình ở trên; việc cần làm, file và thỏa thuận bên trái; trò chuyện bên phải. Trên điện thoại, trò chuyện là một khung riêng chuyển bằng nút "Đơn hàng / Trò chuyện".

## eKYC chạy local (CCCD, webcam, mô hình khuôn mặt)

Sau khi đăng ký, người dùng tải ảnh hai mặt CCCD (đọc mã QR, kiểm tra đủ 18 tuổi, mỗi CCCD một tài khoản qua HMAC), rồi làm 3 thử thách webcam (quay trái, quay phải, chớp mắt, thứ tự do server ký) hoặc tải ảnh chân dung lên khi webcam lỗi. Ảnh mã hoá AES-GCM trong `.runtime/kyc/` và bị xoá ngay khi có quyết định.

- **Mô hình phía trình duyệt** (chỉ hướng dẫn): `cd frontend; npm run models:face` tải MediaPipe Face Landmarker vào `frontend/public/mediapipe/`.
- **Mô hình phía server** (quyết định): `.\scripts\fetch-kyc-models.ps1` tải SCRFD, ArcFace, 2d106 (InsightFace buffalo_l, chỉ dùng phi thương mại) và MiniFASNet V2/V1SE (Apache-2.0) vào `.runtime/models/` (khoảng 290 MB lần đầu, có kiểm SHA-256). `demo-run` tự gọi cả hai script. Chạy bằng ONNX Runtime trên CPU, khoảng 0,4 giây mỗi ảnh.
- **Quyết định với webcam:** server kiểm lại từng khung (một khuôn mặt, nhìn thẳng ở khung 1 và 5, đúng hướng quay, mắt nhắm ở khung chớp, cùng một người suốt phiên), điểm người thật và điểm khớp với ảnh trên CCCD. Đạt rõ ràng và không có cờ nào → `VERIFIED` ngay. Điểm thấp rõ (ảnh in/màn hình, khác người, đổi người giữa chừng) → `REJECTED`, làm lại từ đầu. Không thấy đủ thử thách → giữ bản nháp, làm lại bước webcam. Còn lại → chờ Admin với điểm và bảng số liệu từng khung.
- **Ảnh tải lên** (phương án B) và hồ sơ nhập tay luôn chờ Admin; mô hình chỉ cho điểm tham khảo.
- Ngưỡng mặc định ở `Kyc:Face` (`MatchPassAt` 0,45, `MatchRejectBelow` 0,20, `LivePassAt` 0,70, `LiveRejectBelow` 0,30, …). Admin đổi ngưỡng ở **Quản trị → Hiệu chỉnh ngưỡng eKYC**: lưu vào bảng `KycThresholdChanges` (giữ lịch sử, bản mới nhất áp dụng ngay, `demo-run` không xoá). Ở đó có công cụ so khớp ảnh của nhóm (CCCD + ảnh mặt từng người, ảnh giả) để đề xuất ngưỡng: ảnh chỉ chấm điểm trong bộ nhớ, không lưu. Có thêm bảng điểm các lượt eKYC đã chạy. Thiếu file mô hình thì mọi hồ sơ chờ Admin, gắn cờ "Máy chủ chưa cài mô hình khuôn mặt".
- Kịch bản thử tay: `docs/KICH_BAN_TEST_TONG.md`.
- Test với mô hình thật: `FaceModelTests` chạy khi có `.runtime/models`; phần ảnh mẫu cần `STUDENT_ESCROW_FACE_SAMPLES` trỏ tới thư mục ảnh mẫu của [uniface](https://github.com/yakhyo/uniface/tree/main/assets/source) (repo không giữ ảnh người thật).

## Quy chuẩn demo đã chốt

Người dùng đã chốt phạm vi: **ETH test + thuê thiết kế/lập trình landing page tĩnh**, thanh toán một lần. Chưa tạo token riêng. Đơn phải ghi rõ nội dung, tiêu chí nghiệm thu, số tiền, hạn giao, khoảng phản hồi và các bên trước khi tạo on-chain.

- Loại sản phẩm (từ điều khoản `2026-11-v3`): Buyer chọn khi tạo đơn hoặc đăng yêu cầu, và lựa chọn nằm trong điều khoản được băm. **Mã nguồn** là một `.zip` tối đa 50 MB; **tài liệu** là một `.pdf`, `.docx` hoặc `.pptx` tối đa 20 MB. Server kiểm tra nội dung khớp đuôi file và từ chối Word/PowerPoint có macro. Trước khi tải mã nguồn, Buyer phải tích ô xác nhận nền tảng không kiểm tra an toàn của code. Đơn tạo trước khi có lựa chọn này được coi là mã nguồn.
- Mẫu demo cho mã nguồn: **một ZIP tối đa 50 MB** chứa HTML/CSS/JavaScript, tài nguyên cần thiết và README; không kèm node_modules, .git hoặc cache. Bản demo mẫu có các mục giới thiệu, dịch vụ, bảng giá và liên hệ, hiển thị được trên desktop/mobile; không bao gồm backend, database hoặc hosting trong sản phẩm thuê.
- Bằng chứng: **PNG/JPG/JPEG/PDF, tối đa 5 MB/file, 5 file/đơn**; tổng sản phẩm và bằng chứng tối đa **75 MB/đơn**. Quy ước MB = 1.000.000 byte; giới hạn áp dụng cho nội dung file, không tính multipart overhead.
- File lưu ngoài blockchain, truy cập theo quyền của đơn. Blockchain chỉ lưu SHA-256 của byte file bàn giao. Phiên bản đã gắn với Delivered không được ghi đè. Server không tự giải nén hoặc chạy sản phẩm upload; Buyer/Arbiter nghiệm thu theo điều khoản, không theo việc upload thành công.
- **API phần 04 đã áp dụng giới hạn upload và quyền theo đơn.** `smoke:api` upload ZIP thật; `smoke:local` vẫn dùng hash fixture để kiểm tra contract độc lập. Contract nhận bytes32 hash, không tự kiểm tra định dạng/dung lượng file.

Quy chuẩn chi tiết và kịch bản test cục bộ: `docs/DEMO_SCOPE_AND_TEST_SCENARIOS.md`. Thư mục docs được gitignore; các quy tắc chính ở mục này vẫn đi cùng repo.

## Chạy trên Windows PowerShell

Mở terminal ở `student-escrow`. Script chọn .NET ở `$env:USERPROFILE\.dotnet` trước, vì máy hiện có .NET 10 tại đó. Có thể mở `StudentEscrow.slnx` bằng IDE hỗ trợ .NET 10.

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\dotnet.ps1 --info
powershell -ExecutionPolicy Bypass -File .\scripts\dotnet.ps1 restore StudentEscrow.slnx
powershell -ExecutionPolicy Bypass -File .\scripts\dotnet.ps1 build StudentEscrow.slnx --no-restore
powershell -ExecutionPolicy Bypass -File .\scripts\dotnet.ps1 test StudentEscrow.slnx --no-build
powershell -ExecutionPolicy Bypass -File .\scripts\start-backend.ps1 -NoBuild
```

Swagger: `http://localhost:5180/swagger`. SQL development dùng instance `.\MINHKIEN1`, database mới `StudentEscrowDb`; không dùng database của dự án cũ. Khởi động instance trước. Startup development áp dụng migration vào database này; nếu lỗi, Swagger vẫn mở nhưng `/api/health/ready` trả 503. Phải sửa SQL trước khi coi phần này hoàn thành.

Máy khác: ghi connection string của mình vào biến môi trường `ConnectionStrings__StudentEscrow` hoặc `backend/StudentEscrow.API/appsettings.Local.json` (đã gitignore). Không commit mật khẩu. HTTP + `Encrypt=False` chỉ phục vụ local; triển khai thật cần HTTPS và cấu hình SQL TLS phù hợp.

Nếu tự tạo `StudentEscrowDb` và dùng SQL login, sao chép `appsettings.Local.example.json` thành `appsettings.Local.json` trong thư mục API, rồi điền thông tin thật. Tài khoản kết nối cần quyền migration/đọc/ghi trong database demo. Database rỗng là đủ; API tạo bảng từ migration, không cần tự tạo bảng Users.

Script .NET dùng cache package riêng tại `.runtime/packages` (đã gitignore), không sửa cache của dự án khác. Rider có thể dùng cache mặc định của máy như bình thường.

Không truy cập được NuGet nhưng đủ package trong cache: chạy restore với `--source "$env:USERPROFILE\.nuget\packages" --source .runtime/nuget-feed --force-evaluate -p:NuGetAudit=false`. Nguồn `.runtime/nuget-feed` chỉ có trên máy phát triển hiện tại, không được push; bỏ nguồn này nếu không tồn tại. Đây là chế độ offline tạm thời; không có kết quả kiểm tra advisory mạng. Bình thường giữ NuGet audit và nguồn nuget.org.

## Kiểm tra API thật

Giữ API chạy ở terminal đầu; terminal thứ hai:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\test-api.ps1
```

Script yêu cầu readiness 200, kiểm tra Swagger/JWT, đăng ký/login/profile, email trùng, validation và lỗi 401/404. Mỗi lần chạy tạo một tài khoản `smoke.*@example.test` riêng trong database demo. Không tự xóa dữ liệu hoặc reset database.

Thêm `-PublicOnly` để chỉ kiểm tra HTTP/Swagger/validation/401/404 khi SQL chưa sẵn sàng. Chế độ này không đạt gate SQL và không thay thế smoke test đầy đủ.

Development không đặt `Jwt__SigningKey`: tạo khóa ngẫu nhiên trong bộ nhớ mỗi lần chạy; tài khoản SQL vẫn giữ, token cũ hết hiệu lực sau restart nên login lại. Có thể đặt khóa riêng qua environment để duy trì token. `.env.example` chỉ là mẫu tên biến, ứng dụng không tự đọc `.env`.

Data Protection development cũng dùng bộ nhớ để không đọc/ghi key dùng chung của các dự án khác. Chưa có tính năng cookie cần giữ key qua restart. Production không dùng cấu hình key tạm này.

## Kiểm tra phần 02 – Ví và KYC mock

### Chạy lại backend và smoke test

Nếu API đang chạy trong Rider, **Stop**, restore/build solution rồi chạy lại cấu hình `http` (Development, cổng 5180). Migration `WalletProofAndMockKyc` sẽ thêm `WalletLinks`, `WalletChallenges`, `KycSubmissions` vào `StudentEscrowDb`; giữ nguyên Users, không reset database. `/api/health/ready` phải trả 200.

Hoặc chạy tại terminal trong `student-escrow`:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\dotnet.ps1 restore StudentEscrow.slnx
powershell -ExecutionPolicy Bypass -File .\scripts\dotnet.ps1 build StudentEscrow.slnx --no-restore
powershell -ExecutionPolicy Bypass -File .\scripts\start-backend.ps1 -NoBuild
```

Terminal thứ hai, giữ backend đang chạy:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\test-api.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\test-wallet-kyc.ps1
```

Kết quả mong đợi: `API smoke checks passed` và `Wallet/KYC API smoke checks passed`. Nếu auth trả 429 do chạy lặp nhiều lần, chờ một phút. Script mới kiểm tra chữ ký Ethereum thật, chữ ký sai/sửa message, challenge khác tài khoản, replay, một ví không thuộc hai tài khoản, hai request liên kết đồng thời chỉ một thành công, KYC PASS/REJECTED/resubmit và quyền hồ sơ. Script yêu cầu readiness 200, **không chuyển sang database giả nếu SQL lỗi**.

Mỗi lần chạy tạo hai tài khoản `wallet.smoke.*@example.test` và ví ngẫu nhiên trong database demo. Private key chỉ nằm trong bộ nhớ của chương trình test, không gửi tới server, không in và không lưu; không nạp tiền vào những ví này vì khóa không được giữ lại. Đây không phải test giao dịch blockchain. `dotnet test` chạy 42 ca; HTTP integration test dùng repository riêng trong test host, không thay thế kiểm chứng SQL thật bằng hai script trên.

### API trong Swagger

Đăng ký/login, bấm **Authorize** với accessToken. Các endpoint chỉ sử dụng `sub` trong JWT, không nhận userId để xem/sửa tài khoản khác:

| Endpoint | Mục đích |
|---|---|
| `GET /api/wallets/me` | Ví đã liên kết; tài khoản mới trả `linked: false` |
| `POST /api/wallets/challenges` | Gửi `address`, `chainId` 31337 hoặc 11155111; nhận `challengeId`, `message`, `expiresAt` |
| `POST /api/wallets/link` | Gửi `challengeId`, `signature`; server kiểm tra message đã lưu, không tin message do client gửi |
| `GET /api/kyc/me` | Trạng thái KYC mock của ví/tài khoản hiện tại |
| `POST /api/kyc/submissions` | Nộp dữ liệu mẫu sau khi liên kết ví |

Challenge hết hạn sau 5 phút, nonce ngẫu nhiên và có ràng buộc tài khoản/domain/URI/chain. Nonce được tiêu thụ và ví được tạo trong cùng transaction SQL; unique index trên UserId và Address chống liên kết trùng. Chỉ hỗ trợ chữ ký EOA `personal_sign`, chưa hỗ trợ ví smart contract/EIP-1271. Chưa hỗ trợ thay/xóa ví để tránh bỏ qua chính sách escrow ở phần sau. Chữ ký chứa chain ID để ràng buộc nội dung ký; chưa kiểm tra RPC hoặc số dư hay chuyển mạng MetaMask tự động.

Định dạng nội dung dựa trên [EIP-4361](https://eips.ethereum.org/EIPS/eip-4361); xác minh bằng Nethereum theo [EIP-191](https://eips.ethereum.org/EIPS/eip-191), không phải transaction. Đây là luồng liên kết ví vào tài khoản JWT, không tuyên bố cung cấp đầy đủ SIWE login/session. `Wallet:Domain`/`Wallet:Uri` là cấu hình server tin cậy; nếu đổi cổng/domain, sửa hai giá trị tương ứng trong appsettings.Local.json, không lấy từ input client.

### Ký thử bằng MetaMask khi chưa có frontend

Mở Swagger local trên trình duyệt đã cài MetaMask, dùng ví demo của bạn (không dùng ví giữ tiền thật). Sau khi gọi `/api/wallets/challenges`, giữ nguyên message nhận được. Trong DevTools Console của **trang local**, chạy:

```javascript
const [account] = await window.ethereum.request({ method: "eth_requestAccounts" });
const challenge = JSON.parse(prompt("Dán toàn bộ JSON response của challenge từ Swagger"));
if (challenge.address.toLowerCase() !== account.toLowerCase()) throw new Error("MetaMask đang chọn sai ví");
const message = challenge.message;
const messageHex = "0x" + Array.from(new TextEncoder().encode(message), value => value.toString(16).padStart(2, "0")).join("");
const signature = await window.ethereum.request({ method: "personal_sign", params: [messageHex, account] });
console.log({ address: account, signature });
```

Trước đó phải tạo challenge bằng đúng `account`; ký trong thời hạn 5 phút. Dán toàn bộ JSON giúp JSON.parse khôi phục xuống dòng thật, tránh ký sai chuỗi literal `\\n`. Xem rõ nội dung trên popup MetaMask trước khi đồng ý; chữ ký này chỉ liên kết ví, không yêu cầu gas/chuyển tiền. Gửi chữ ký cùng challengeId vào `/api/wallets/link`. Không nhập private key/seed phrase vào Swagger hoặc Console. Nếu trình duyệt không inject MetaMask ở trang này, dùng smoke script để kiểm tra trước, tích hợp nút ký trực tiếp ở phần frontend sau. Tham khảo [hướng dẫn ký của MetaMask](https://docs.metamask.io/metamask-connect/evm/guides/sign-data/).

### Dữ liệu KYC mẫu

Chỉ dùng thông tin giả; chưa upload giấy tờ/ảnh thật, chưa OCR, nhận diện khuôn mặt hoặc AI. Hai reference dưới đây là tên fixture do server kiểm tra, không phải đường dẫn file:

```json
{
  "fullName": "Demo Student",
  "studentNumber": "DEMO-123456",
  "documentReference": "DEMO-DOCUMENT-PASS",
  "selfieReference": "DEMO-SELFIE-PASS"
}
```

- Cả hai PASS → `VERIFIED`; đổi document thành `DEMO-DOCUMENT-FAIL` hoặc selfie thành `DEMO-SELFIE-FAIL` → `REJECTED`, kèm reasonCode.
- Trạng thái do server quyết định, không nhận `status` từ client. KYC REJECTED có thể nộp lại; VERIFIED không cho người dùng thay thế/hạ trạng thái.
- Hiện giữ một hồ sơ KYC hiện tại cho mỗi ví; nộp lại thay hồ sơ REJECTED trong transaction, kiểm tra rowversion chống ghi đè đồng thời. Chưa cung cấp lịch sử kiểm duyệt/audit đầy đủ.
- Response luôn có `isMock: true`, `onChainVerificationStatus: "NOT_IMPLEMENTED"`, `canCreateEscrow: false`. **VERIFIED mock trong SQL không có nghĩa ví đã được xác minh trong smart contract.**
- Mock chỉ bật ở Development (`Kyc:EnableMockVerification`); startup từ chối bật mock ở Production. Không dùng API này làm dịch vụ định danh thật.

## Thư mục

```text
backend/      API / Application / Domain / Infrastructure
tests/        test auth/ví/KYC và chương trình smoke HTTP có ký Ethereum
scripts/      chọn SDK, chạy backend, smoke test HTTP
blockchain/   contract Solidity, test Hardhat, ABI, deploy và smoke local
frontend/     React/MetaMask, giao diện demo trắng–đen và test trình duyệt
analytics/    console huấn luyện ML.NET, mô hình đã lưu, dữ liệu giả lập
docs/         ghi chú cục bộ, không push
```

`frontend/` chứa React/MetaMask và giao diện các vai trò ở phần 05. Phần 04 nối API/file với contract qua Nethereum worker; contract vẫn là nguồn sự thật cho tiền/trạng thái. Phần 06 ở `analytics/`. Phần 07 (Sepolia, kiểm thử tích hợp và video demo) chưa triển khai.
