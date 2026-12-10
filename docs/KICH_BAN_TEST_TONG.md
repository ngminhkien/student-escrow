# Kịch bản test tổng (10/12/2026)

Danh sách thử tay cho những phần đã code nhưng chủ dự án chưa thử: **GĐ 6** (đơn phát sinh), **GĐ 7** (tranh chấp qua chat) và **GĐ 12** (eKYC: CCCD, webcam, mô hình khuôn mặt, hiệu chỉnh ngưỡng). Mỗi mục có các bước làm và kết quả mong đợi. Đánh dấu `[x]` khi đạt; khi không đạt, ghi vào bảng ở cuối.

Thứ tự gợi ý: phần 0 → 1 (khởi động nhanh) → 2 → 3 → 4 (eKYC, cần cả nhóm) → 5.

---

## 0. Chuẩn bị

1. Bật SQL Server (service `MSSQL$MINHKIEN1`, cần quyền admin).
2. Đóng hết cửa sổ cũ (Hardhat node, API, frontend), rồi ở thư mục `student-escrow` chạy:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\demo-run.ps1 -Restart
   ```
   - Script làm chain mới, sao lưu database rồi xoá **toàn bộ dữ liệu demo**: đơn, chat, tranh chấp, tiền, và **mọi tài khoản** (kèm ví, hồ sơ và ảnh eKYC). Chỉ giữ tài khoản Admin (ví Hardhat #0) và ngưỡng eKYC đã lưu.
   - Lần đầu script tải mô hình eKYC khoảng 290 MB, sau đó mở API và frontend.
   - Chờ đến khi in "Sẵn sàng: http://localhost:5173".
3. Mở `http://localhost:5173` trong **hai trình duyệt** (hoặc một cửa sổ thường và một cửa sổ ẩn danh) để đăng nhập hai vai cùng lúc.
4. Trong MetaMask (nếu dùng): Settings → Advanced → xoá dữ liệu hoạt động, vì chain đã mới.
5. Khi có lỗi, xem log đầy đủ ở `.artifacts\logs\api.log` (API) và `.artifacts\logs\node.log` (Hardhat node). Đừng bấm chuột vào trong các cửa sổ này: Windows tạm dừng chương trình khi đang chọn chữ (tiêu đề hiện "Select"); bấm Esc để chạy tiếp.

**Tài khoản:** sau mỗi lần `-Restart` chỉ còn tài khoản Admin. Mọi tài khoản khác đăng ký lại từ đầu, nên phần đăng ký cũng demo được.

| Vai | Email | Ghi chú |
|---|---|---|
| Admin (Arbiter) | Tài khoản của bạn giữ ví Hardhat #0 | Được giữ qua mỗi lần chạy |
| Buyer, Seller | Đăng ký mới (ví lưu ký) | Cần KYC `VERIFIED` và Admin xác minh ví trên chain mới tạo và ký quỹ đơn được |
| Kế toán | Đăng ký lại `accountantAdmin@gmail.com` | Nhận diện theo email, nên chỉ cần đăng ký lại |

Số dư mọi tài khoản bắt đầu từ 0: nạp tiền cho Buyer bằng **Ví → Nạp tiền** (cổng giả lập đang bật trong `appsettings.Local.json`).

**Tự tạo các đơn cần dùng** (Buyer 1 → Seller 1, trừ đơn D):

| Đơn | Làm đến bước | Dùng cho |
|---|---|---|
| A. Website bán hàng mini | Buyer tạo đơn, chưa ký quỹ | Mục 1, mục 2 (không có nút đề xuất) |
| B. Ứng dụng quản lý thư viện (mã nguồn) | Seller chấp nhận, Buyer ký quỹ | Mục 2 (đơn phát sinh) |
| C. API REST quản lý sinh viên | Ký quỹ, Seller bàn giao | Mục 3.1 (mở tranh chấp) |
| D. Game 2D (Buyer 2 → Seller 2) | Ký quỹ, bàn giao, Buyer 2 mở tranh chấp | Mục 3.2 (Arbiter) |
| E. Script sao lưu | Ký quỹ, bàn giao, Buyer chấp nhận | Mục 1 (chat bị khoá khi hoàn tất) |

---

## 1. Khởi động nhanh (các phần đã thử trước đây)

Vừa làm vừa tạo các đơn A–E ở bảng trên.

- [ ] Ví → Nạp tiền (cổng giả lập) cho Buyer: số dư tăng.
- [ ] Buyer tạo đơn A: Seller thấy đơn trong vài giây; Seller bấm chấp nhận, Buyer thấy trạng thái đổi.
- [ ] Chat của một đơn: Buyer gửi tin, Seller thấy trong khoảng 1–3 giây; đính kèm PNG/PDF nhỏ, bên kia tải được.
- [ ] Ký quỹ, bàn giao, chấp nhận đơn E: số dư Buyer giảm, Seller nhận tiền; ô chat bị khoá, vẫn đọc được lịch sử.

---

## 2. GĐ 6: Đơn phát sinh

Dùng **đơn B** (đã ký quỹ), Buyer 1 và Seller 1 mở ở hai trình duyệt.

- [ ] **Đề xuất:** Seller 1 mở đơn, trong cột chat bấm đề xuất đơn phát sinh, nhập giá (ví dụ 30.000 ₫), hạn giao, mô tả, tiêu chí, rồi gửi. Cả hai bên thấy thẻ đề xuất trong chat, có nút "Đồng ý / Từ chối" ở phía Buyer, ghi hạn 24 giờ.
- [ ] **Từ chối:** Buyer 1 bấm Từ chối. Thẻ chuyển "Đã từ chối", không có đơn mới.
- [ ] **Đồng ý:** Buyer 1 đề xuất một đơn phát sinh khác, Seller 1 đồng ý. Có đơn mới trong danh sách với nhãn **"Phát sinh của đơn #…"**, cùng Arbiter và loại sản phẩm với đơn gốc.
- [ ] **Luồng thường cho đơn mới:** Buyer tạo đơn trên chain → Seller chấp nhận → Buyer ký quỹ. Số dư Buyer giảm đúng giá đơn phát sinh; tiền đơn gốc không đổi.
- [ ] **Chung phòng chat:** tin gửi trong đơn phát sinh hiện ở cùng phòng chat với đơn gốc.
- [ ] **Giới hạn 3:** tạo thêm đề xuất đến khi đủ 3 (tính cả đề xuất đang chờ): lần thứ 4 bị chặn kèm thông báo.
- [ ] **Chỉ đơn mã nguồn:** với một đơn tài liệu (nếu có), không thấy nút đề xuất đơn phát sinh.
- [ ] **Chỉ khi đã ký quỹ:** đơn A (chưa ký quỹ) không có nút đề xuất.

---

## 3. GĐ 7: Tranh chấp qua chat

### 3.1. Mở tranh chấp (Buyer)

Dùng **đơn C** (đã bàn giao), đăng nhập Buyer 1.

- [ ] Bấm mở tranh chấp: phải chọn lý do và ghi chi tiết; thiếu thì không gửi được.
- [ ] Sau khi gửi (ký trên chain): đơn thành `Disputed`; trong chat có tin hệ thống mở vụ việc kèm lý do.
- [ ] Seller 1 thấy cùng tin hệ thống và vẫn chat được.

### 3.2. Arbiter (Admin)

Dùng **đơn D** (đang tranh chấp), đăng nhập tài khoản Admin.

- [ ] Admin mở được chat của đơn, **chỉ đọc** (không có ô nhập tin thường).
- [ ] **Yêu cầu bổ sung bằng chứng:** chọn bên (Buyer hoặc Seller), ghi nội dung, đặt hạn. Trong chat của hai bên hiện tin hệ thống ghi rõ gửi cho ai và hạn.
- [ ] Bên được yêu cầu tải file lên trong chat.
- [ ] **Hồ sơ Arbiter:** thấy lý do tranh chấp, danh sách file kèm hash so với chain, và nhật ký ai đã tải file nào.
- [ ] **Phán quyết:** chia tiền (ví dụ 70% Seller) bắt buộc kèm lý do; thiếu lý do thì không gửi được. Sau khi ký, đơn thành `Resolved`, hai bên thấy thẻ phán quyết có lý do ngay sau sự kiện Resolved, số dư thay đổi đúng tỷ lệ.
- [ ] Buyer 2 và Seller 2 không thấy điểm rủi ro ở bất kỳ đâu (điểm rủi ro chỉ dành cho Admin).

---

## 4. GĐ 12: eKYC (CCCD, webcam, mô hình khuôn mặt)

### 4.0. Cách server quyết định (5 quy tắc, cần chốt sau khi test)

Server chấm hai điểm cho bước webcam:
- **Điểm người thật** (0–1): 0 là ảnh in hoặc màn hình, 1 là người thật ngồi trước camera.
- **Điểm khớp** (thường −0,1 đến 0,9): so khuôn mặt trên webcam với ảnh trên CCCD. Cùng người thường 0,4–0,8, khác người gần 0.

Hai điểm đó cho ra một trong năm kết quả:
1. **Duyệt ngay** (`VERIFIED`, không qua Admin): cả hai điểm cao (mặc định người thật ≥ 0,70 và khớp ≥ 0,45), **và** hồ sơ không có gì cần chú ý (không nhập tay, tên khớp tài khoản, ảnh không mờ…).
2. **Từ chối ngay** (`REJECTED`): điểm người thật rất thấp (< 0,30, nghi ảnh giả), điểm khớp rất thấp (< 0,20, người khác), hoặc khuôn mặt đổi giữa các khung hình. Người dùng làm lại từ bước CCCD.
3. **Cho làm lại bước webcam**: server không thấy đủ thử thách trong 5 khung hình (quay trái, quay phải, chớp mắt, nhìn thẳng). Không phải tải lại CCCD.
4. **Chờ Admin** (`PENDING`): mọi trường hợp còn lại, kèm điểm và bảng số liệu từng khung.
5. **Ảnh tải lên** thay cho webcam: luôn chờ Admin; mô hình chỉ cho điểm tham khảo.

Ngưỡng xem và sửa ở **Quản trị → Hiệu chỉnh ngưỡng eKYC**; khung này cũng giải thích lại 5 quy tắc với ngưỡng đang dùng. Sau mục 4, chốt: giữ nguyên, đổi ngưỡng, hay đổi quy tắc (ví dụ không bao giờ tự từ chối).

**Lưu ý chung:**
- Mỗi người cần một **tài khoản mới** (đăng ký, ví lưu ký). Một tài khoản đã `VERIFIED` không làm lại được; muốn thử lại thì tạo email khác, hoặc chạy lại `-Restart` để xoá hết tài khoản.
- Một CCCD chỉ giữ được cho một tài khoản đang chờ hoặc đã duyệt. Muốn dùng lại CCCD cho tài khoản khác thì Admin từ chối hồ sơ cũ trước, hoặc chạy lại `-Restart`.
- Ảnh CCCD chụp bằng điện thoại, đủ sáng, thấy đủ 4 góc và mã QR rõ nét. Không chụp qua màn hình. Ảnh lớn (điện thoại 48–50 MP, trên 10 MB) được trình duyệt tự thu nhỏ trước khi gửi.
- Webcam: ngồi nơi đủ sáng, không ngược sáng, bỏ khẩu trang và kính râm.

### 4.1. Hiệu chỉnh ngưỡng trước (GĐ 12d)

Nên làm **trước** 4.2, vì ngưỡng mặc định mới chỉ thử trên ảnh mẫu, chưa thử với CCCD thật và webcam 720p của máy.

Chuẩn bị cho mỗi thành viên (2–4 người):
- 1 ảnh mặt trước CCCD (chụp bằng điện thoại).
- 2–3 ảnh khuôn mặt chụp bằng **webcam của máy demo** (ứng dụng Camera của Windows), nhìn thẳng, đủ sáng.

Chuẩn bị ảnh giả (2–4 ảnh): mở ảnh mặt một thành viên trên điện thoại, đưa trước webcam rồi chụp bằng ứng dụng Camera; thêm một ảnh in nếu có.

- [ ] Admin → **Hiệu chỉnh ngưỡng eKYC**: thấy khung "Server quyết định thế nào" và ngưỡng đang dùng ("Giá trị mặc định trong appsettings").
- [ ] Ở "So khớp ảnh của nhóm": nhập tên, chọn ảnh CCCD và ảnh khuôn mặt cho từng người, chọn các ảnh giả, rồi bấm **Chấm điểm và đề xuất**. Mất vài giây đến vài chục giây.
- [ ] Bảng kết quả hợp lý:
  - Cột "Khớp CCCD của mình" cao, thường > 0,35.
  - Cột "Cao nhất với CCCD người khác" thấp, thường < 0,2.
  - "Người thật" cao với ảnh thật và thấp với ảnh giả.
  - Có dòng nào "Số mặt" = 0 thì chụp lại ảnh đó.
- [ ] Đọc phần **Đề xuất** và các ghi chú (ví dụ "x/y ảnh cùng người dưới ngưỡng duyệt: sẽ chờ Admin").
- [ ] Bấm **Điền ngưỡng đề xuất vào ô trên**, rồi **Lưu ngưỡng**. Dòng trạng thái đổi thành "Do … đặt lúc …"; lịch sử có một dòng mới.
- [ ] Bấm **Điền giá trị mặc định** rồi lưu để quay về mặc định; lưu lại ngưỡng đề xuất nếu muốn dùng nó.
- [ ] Nhập ngưỡng sai (ví dụ "Duyệt ngay khi điểm khớp" nhỏ hơn "Từ chối khi điểm khớp") rồi lưu: bị từ chối kèm thông báo.

**Ghi lại** để báo: các con số trong bảng (chụp màn hình được), ngưỡng đề xuất, ngưỡng đã lưu.

### 4.2. Kịch bản demo (thử bằng người thật)

**K1. Đi trọn luồng và được duyệt tự động**
- [ ] Đăng ký tài khoản mới với họ tên **giống trên CCCD**. Sau khi đăng ký, màn eKYC tự mở.
- [ ] Tải hai mặt CCCD: hệ thống đọc mã QR, hiện họ tên, ngày sinh, 4 số cuối CCCD.
- [ ] Bước 2, webcam: bấm Bắt đầu, làm 3 thử thách theo thứ tự hiện trên màn hình. Gửi xong, chờ vài giây.
- [ ] Kết quả mong đợi: **Đã xác minh** ngay, không qua Admin.
  - Nếu ra "Chờ Admin": Admin mở hồ sơ, xem bảng "Kết quả mô hình khuôn mặt" để biết điểm nào dưới ngưỡng, rồi ghi lại.
- [ ] Admin → Hồ sơ eKYC → tab "Đã duyệt": thấy hồ sơ, nhật ký ghi "Hệ thống (tự động)", ảnh đã xoá.
- [ ] Tài khoản → KYC `VERIFIED`. Để tạo và ký quỹ đơn, Admin vẫn phải xác minh ví trên chain như trước.

**K2. Ảnh hoặc video người khác trước webcam**
- [ ] Tài khoản mới, tải CCCD của chính người làm. Ở bước webcam, đưa điện thoại hiện ảnh (hoặc video) mặt người đó trước camera.
- [ ] Mong đợi một trong hai:
  - Trình duyệt không cho qua thử thách (ảnh không quay đầu hay chớp mắt được).
  - Nếu qua được (ví dụ video), server từ chối **"Khuôn mặt trước webcam có dấu hiệu là ảnh in hoặc màn hình"**, hoặc chuyển chờ Admin với cờ "Chưa chắc là người thật trước camera".
- [ ] Ghi lại điểm người thật (Admin xem ở bảng "Điểm các lượt eKYC đã chạy").

**K3. CCCD của người khác**
- [ ] Tài khoản mới, tải CCCD của thành viên A, nhưng thành viên B làm bước webcam.
- [ ] Mong đợi: bị từ chối **"Khuôn mặt không khớp ảnh trên CCCD"**, hoặc chờ Admin với cờ "Khuôn mặt chưa khớp rõ…". Không bao giờ được duyệt ngay.
- [ ] Có cờ "Tên trên CCCD khác tên tài khoản" nếu tên tài khoản là của B.

**K4. Tải ảnh lên thay webcam (phương án B)**
- [ ] Ở bước webcam, bấm "Tải ảnh chân dung lên thay thế", chọn một ảnh chân dung rõ mặt.
- [ ] Mong đợi: **Chờ Admin**, kể cả khi điểm cao. Admin thấy điểm người thật, điểm khớp và bảng số liệu.
- [ ] Admin duyệt (lý do không bắt buộc) hoặc từ chối (lý do bắt buộc 5–500 ký tự). Người dùng thấy lý do từ chối và gửi lại được.

**K5. Chưa đủ 18 tuổi** (chỉ khi có CCCD phù hợp)
- [ ] Tải CCCD người dưới 18 tuổi: bị từ chối ngay "Chưa đủ 18 tuổi", không lưu ảnh nào, không gửi lại được bằng CCCD đó.

### 4.3. Các trường hợp khác của eKYC

- [ ] **Không đọc được QR:** tải ảnh mờ hoặc che QR. Hệ thống báo không đọc được và cho nhập tay. Nhập tay xong thì hồ sơ luôn chờ Admin (cờ "Nhập tay vì không đọc được QR"), kể cả khi webcam đạt.
- [ ] **Ảnh CCCD kém:** ảnh quá tối, chói hoặc mờ bị chặn ngay kèm hướng dẫn chụp lại.
- [ ] **Một CCCD hai tài khoản:** tài khoản X đang chờ hoặc đã duyệt với CCCD đó; tài khoản Y tải cùng CCCD thì bị báo "CCCD này đã được dùng cho một tài khoản khác".
- [ ] **Làm lại bước webcam:** cố ý không làm đúng (ví dụ không quay đầu đủ): trình duyệt báo hết thời gian và có nút "Thử lại". Không phải tải lại CCCD.
- [ ] **Webcam bị từ chối quyền:** chặn quyền camera trong trình duyệt. Có thông báo và nút chuyển sang tải ảnh.
- [ ] **Để sau:** bấm "Để sau" ở màn eKYC. Vẫn dùng được các chức năng không cần KYC; Tài khoản có nút "Tiếp tục xác minh".
- [ ] **Bản nháp bỏ dở:** tải CCCD rồi bỏ đó. Sau 24 giờ bản nháp và ảnh tự xoá (khó thử tay, có test tự động).
- [ ] **Riêng tư:** sau khi hồ sơ được duyệt hoặc từ chối, Admin mở lại hồ sơ thấy "Ảnh đã xoá lúc …". Thư mục `.runtime/kyc/` không còn thư mục của hồ sơ đó.

---

## 4b. GĐ 11: Hợp đồng phần mềm (thêm 10/12)

Cần chạy lại `demo-run.ps1 -Restart` để có migration và điều khoản `2026-12-v4`. Buyer 1, Seller 1 ở hai trình duyệt. Thời gian phản hồi để mặc định 300 giây (đơn demo).

- [ ] **Điều khoản phần mềm:** Buyer 1 tạo đơn C bằng email, chọn "Seller giữ quyền, Buyer được sử dụng", 1 lần yêu cầu sửa, 30 ngày hỗ trợ, ghi danh sách bàn giao. Chi tiết đơn (cột phải) hiện đủ các mục này. Seller chấp nhận, Buyer ký quỹ.
- [ ] **Phụ lục:** trong chat đơn C, Buyer bấm "Đề xuất phụ lục điều chỉnh", nhập tiêu đề và nội dung. Seller thấy thẻ có nút "Đồng ý phụ lục"; bấm đồng ý. Thẻ đổi thành "Phụ lục số 1" kèm hash. Đề xuất thêm một phụ lục và để bên kia từ chối: không có số, không có hash.
- [ ] **Một phụ lục chờ:** khi đang có phụ lục chờ, đề xuất thêm bị chặn kèm thông báo.
- [ ] **Bản xem trước:** Seller bấm "Gửi bản xem trước", chọn một ảnh PNG/JPG. Buyer thấy thẻ "Bản xem trước vòng 1", ghi chú rồi "Yêu cầu sửa". Seller gửi ảnh khác (vòng 2): Buyer chỉ còn "Đạt" (nút "Yêu cầu sửa" mờ, ghi đã dùng hết 1 lần). Bấm "Đạt". Seller không gửi thêm được.
- [ ] **Hợp đồng tổng hợp:** bấm "Xem hợp đồng tổng hợp": có các bên, điều khoản phần mềm, phụ lục số 1 kèm hash, hai vòng xem trước; "Hash hợp đồng hiện hành" bằng hash phụ lục số 1. Bấm "In / Lưu PDF", chọn "Microsoft Print to PDF": bản in chỉ có phần hợp đồng.
- [ ] **Phụ lục sau bàn giao:** Seller bàn giao đơn C. Nút đề xuất phụ lục và gửi bản xem trước biến mất.
- [ ] **Bảo hành:** Buyer 1 tạo đơn D 100.000 ₫, tick "Giữ lại 10%". Danh sách có hai đơn: 90.000 ₫ và 10.000 ₫ (nhãn "Bảo hành của đơn #…", tiêu đề "Bảo hành 14 phút cho đơn: …"). Ký quỹ cả hai. Ở đơn bảo hành, Seller bấm "Bắt đầu bảo hành" trước khi đơn chính hoàn tất: bị báo "Bảo hành bắt đầu sau khi đơn chính hoàn tất".
- [ ] Hoàn tất đơn chính (Seller giao, Buyer nghiệm thu). Seller bấm lại "Bắt đầu bảo hành": file sản phẩm xuất hiện trong đơn bảo hành; xác nhận bàn giao. Hạn phản hồi của đơn bảo hành là khoảng 14 phút sau. Hết 14 phút không tranh chấp: Seller nhận 10%.
- [ ] **Tổng tiền lẻ:** tick bảo hành với 100.500 ₫: bị từ chối (cần bội số 1.000 ₫).
- [ ] **Chia mốc:** Buyer 1 tạo đơn E, bấm "Thêm mốc" hai lần, nhập nội dung, tiền, hạn tăng dần. Danh sách có ba đơn ("Mốc 1 của đơn chia mốc", "Mốc 2 của đơn #…", "Mốc 3 của đơn #…"), mỗi đơn ký quỹ và bàn giao riêng, chat chung một phòng. Đặt hạn mốc 2 sớm hơn mốc 1: bị từ chối. Khi đã thêm mốc, ô giữ lại bảo hành bị khoá.

- [ ] **Hồ sơ Seller (GĐ 8):** Buyer 2 đăng một yêu cầu trên Sàn, Seller 1 gửi đề xuất. Buyer 2 mở yêu cầu, bấm "Xem hồ sơ Seller" ở đề xuất của Seller 1: thấy "Đã xác minh danh tính", số đơn hoàn thành và tỷ lệ hoàn thành khớp với các đơn C, D, E vừa làm. Seller 1 không có nút này.

---

## 4c. GĐ 13 (AI) và GĐ 9 (rủi ro v2) (thêm 10/12)

Cần khoá Gemini trong `appsettings.Local.json` (xem README mục "AI"). Không có khoá thì kiểm tra rằng không có nút AI nào, rồi bỏ qua các bước AI.

- [ ] **Gợi ý tiêu chí:** Buyer 2 mở Sàn → Đăng yêu cầu, nhập tiêu đề và mô tả (thử thêm một số điện thoại và email vào mô tả) → "Gợi ý tiêu chí bằng AI". Ô tiêu chí được điền 4–8 dòng, sửa được trước khi đăng.
- [ ] **Tóm tắt tranh chấp:** với đơn đang tranh chấp (mục 3), Admin mở đơn → Hồ sơ tranh chấp → "Tóm tắt tranh chấp". Có tóm tắt, ý từng bên, câu nên hỏi; không có tỷ lệ chia tiền; không có tên thật, email hay số điện thoại nào trong tóm tắt.
- [ ] **Kiểm duyệt:** Buyer 2 đăng một yêu cầu "Làm hộ bài thi cuối kỳ môn X tối nay". Admin → Quản trị → "Kiểm tra bằng AI": yêu cầu bị đánh dấu. Bấm "Ẩn yêu cầu này": Seller 1 tải lại Sàn không còn thấy; Buyer 2 thấy trạng thái "Admin đã ẩn".
- [ ] **Hết hạn mức hoặc mất mạng:** tắt mạng rồi bấm một nút AI: báo lỗi rõ ràng, các chức năng khác vẫn chạy.
- [ ] **Rủi ro v2:** Admin → Phân xử: danh sách đơn có cột "Rủi ro" và bộ lọc "Mức rủi ro (tham khảo)". Buyer, Seller không thấy cột này.

---

## 5. Sau khi test

- [ ] Chốt 5 quy tắc ở 4.0: giữ nguyên, đổi ngưỡng (đã lưu ở trang hiệu chỉnh), hay đổi quy tắc.
- [ ] Gửi lại bảng lỗi dưới đây (kèm ảnh chụp màn hình nếu có) để Claude sửa.
- [ ] Trước buổi demo thật: đổi `Payments:MockEnabled = false`, `Sepay:Enabled = true` nếu muốn dùng SePay thật.

### Bảng ghi lỗi

| Mục | Bước | Kết quả thực tế | Mong đợi | Ảnh chụp |
|---|---|---|---|---|
| | | | | |
