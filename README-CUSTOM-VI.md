# FM27 Wonderkid Scout — bản tùy chỉnh

## Hướng làm hiện tại · FM27Editor-Shinryo

Từ01/12/2026 tiếp tục trên chính bản fork GPL này, giữ backend và các tùy chỉnh cũ, thay vì phát triển bản viết lại ShinScout riêng. UI/UX desktop sẽ đối chiếu bộ13 ảnh mới trong thư mục fm27redesign của chủ dự án. Giữ giấy phép và ghi nguồn upstream; không thay editor/shortcut cũ hoặc tự ghi vào game trong quá trình làm nền.

Đã giữ bản sao thay đổi local trước khi tiếp tục. Hai lỗi ở lần kiểm tra ban đầu đã được sửa: RNG generation không biến thiên và nhãn Important Matches bị cắt. Lần kiểm tra 01/12/2026 đạt 1812 test Core và 426 test App, chạy nền với FM27_EDITOR_HEADLESS_TESTS=1. Đây không phải bằng chứng đã QA cửa sổ native hay ghi/đọc lại save thật.

Squad Builder dùng ba vùng ở độ rộng desktop: thiết lập, sân, ứng viên. Sân đổi kích thước hình học, giữ cỡ chữ và nút; kiểm tra sáu sơ đồ ở 900/1100/1600px không có ô vượt sân hoặc chồng nhau. Nền navy và điểm nhấn xanh dùng chung với giao diện còn lại; vẫn giữ chuyển giao diện sáng/tối.

Mã nguồn nền: Football Manager 27 Editor v1.5.6, GPL-3.0-or-later. Bản build local giữ version 0.0.0 để không tự tải bản upstream đè các tính năng tùy chỉnh.

## Chạy

Bản preview fork mới: `output/FM27Editor-Shinryo-20261201-ForkPreview/FM27Editor-Shinryo.exe`, tự kèm .NET runtime. Mở game và tải save, chạy editor rồi bấm **Tải dữ liệu Game**; không cần nhập JSON. Giữ thư mục offsets cạnh exe. Cửa sổ có tên **FM27Editor-Shinryo**. Chưa tự mở bản preview để tránh chiếm màn hình.

Bản cũ `output/Squad-layout-v7/Fm27Editor.exe` và shortcut **FM27 Wonderkid Scout** trên Desktop vẫn được giữ nguyên, không trỏ sang preview mới.

## Make Wonderkid

Bấm **Make Wonderkid** trong banner hoặc thanh tab bên trái. Chọn mức buff, sửa CA từ/đến và trần PA, chọn vị trí và role. Có thể tắt phối traits. **Random / xem trước** tạo phương án, chưa ghi vào game; **Đưa vào bản nháp** đưa các giá trị vào luồng Save chung. Kiểm tra rồi bấm **Save** trên thanh công cụ; Continue trong FM để thấy cập nhật.

Vị trí có tên đầy đủ và độ quen /20. Role có tên đầy đủ, nhiệm vụ và mức phù hợp hiện tại; bộ lọc tách Tấn công/Hỗ trợ/Phòng ngự/Bọc lót/Dập. AM và CM có danh sách role riêng. Thẻ hướng dẫn nêu cách vận hành, chỉ số trọng tâm/hỗ trợ, điểm cần bù và traits gợi ý. Phong cách Possession/HighPress/CounterAttack thay đổi trọng tâm phân bổ thuộc tính trong cùng ngân sách CA.

Mặc định: Chicken 100–120, Low 120–130, Normal 130–150, Pro 150–170, ProMax 170–185, Imba 185–200. CA tối đa tự giới hạn theo PA đã chọn; khoảng hoàn toàn cao hơn PA bị từ chối. **Lưu khoảng CA cho mức này** lưu cấu hình qua lần mở app sau.

Thuộc tính có sở trường theo role và được cân với RCA ước tính hiện có của editor; giữ nguyên tuổi, độ quen vị trí, chân thuận/nghịch và chỉ số ẩn. Các cờ traits nghỉ hưu/không xác định được giữ nguyên. Thói quen di chuyển/phối hợp được phối theo role; các cặp xung đột trong nhóm quản lý được xử lý. RCA vẫn là ước tính, không phải bảo đảm mô phỏng dài hạn của game.

Bản v3 QA lấy vị trí, chân thuận và PA từ bản nháp hiện tại; giữ các chỉnh sửa chỉ số ẩn. Nếu chỉnh sửa bản nháp sau khi tạo preview, cần random lại trước khi áp dụng. IF/IW chỉ được gợi ý trait cắt vào trong khi chân phía trong đạt ngưỡng phù hợp của tool (12/20); đây là quy tắc gợi ý, không phải điều kiện bắt buộc của game.

## Squad Builder

**Squad Builder là tab chính**, ngang hàng Cầu thủ/CLB/Nhân sự, không nằm trong hồ sơ cầu thủ. Nguồn scout mặc định là **toàn bộ dữ liệu đã tải**, kể cả cầu thủ ngoài CLB. Chọn CLB phân tích hoặc bấm **Đội của tôi** để xem tactics/youth; lựa chọn CLB này không đổi nguồn scout mặc định.

- **Scout vị trí:** chọn sơ đồ, phong cách; bấm ô trên sân → top 100 ứng viên, rating và giải thích. **Xếp vào vị trí** chỉ là mô phỏng, không sửa game. Một cầu thủ không chiếm hai ô.
- **Đội trẻ:** chọn CLB, tuổi tối đa, vị trí/role rồi bấm Đánh giá. Có hạng hiện tại, trần PA giả định, CA/PA, dư địa và so với mốc top 3 cầu thủ lớn hơn tuổi lọc tại CLB. Chọn cầu thủ → Mở hồ sơ / Potential Scout để đối chiếu giống ai.
- **Đối thủ kế tiếp:** hiện phải chọn CLB/sơ đồ/phong cách đối thủ tay, vì chưa có bộ đọc lịch đấu và tactics đối thủ xác minh. Hiển thị gợi ý matchup và so thuộc tính trung bình toàn CLB; chưa coi là XI xuất phát hoặc cặp đối đầu chắc chắn.

**Nguồn chiến thuật → FMBase:** đọc danh sách bài trong mục FM27 Tactics, chọn bài hoặc dán link FMBase rồi đọc tên file tactics. Chọn tactic → Dùng sơ đồ để scout. Hiện chỉ nhận diện sơ đồ từ tên file, không giải mã role/chỉ dẫn trong .fmf; giao diện ghi rõ và cho chỉnh tay. Không gán thứ hạng "trend" hoặc hiệu quả khi nguồn không cung cấp.

Hạng: F <35; E ≥35; D ≥45; C ≥55; B ≥65; A ≥75; A+ ≥85; S ≥90; S+ ≥95. Điểm dùng 80% thuộc tính role + 20% thuộc tính phong cách, điều chỉnh theo độ quen vị trí và một số traits. Không phải xác suất thắng.

**Đọc chỉ dẫn tactics từ game** đọc sáu mã chỉ dẫn của từng slot tactic bằng reader có sẵn. Đã thấy hai slot của Chelsea trong save hiện tại. Chưa xác minh được slot đang active, sơ đồ, role/duty hoặc đối thủ kế tiếp: các đầu vào này hiện chọn tay, giao diện ghi rõ.

## Potential Scout

Chọn vị trí, role và phong cách rồi bấm **So sánh hiện tại / tiềm năng**. Hai bảng đối chiếu với cầu thủ cùng vị trí trong dữ liệu đang tải: hiện tại và giả định phát triển tới PA. So sánh phong cách dựa trên tương quan thuộc tính; xếp hạng còn xét chênh CA. Khi CA đã đạt PA, không tự thêm tăng trưởng. PA chưa xác định không được suy thành một con số cố định. Không kết luận chắc chắn một cầu thủ sẽ trở thành ngôi sao.

## Kiểm chứng và giới hạn

Đã thử đọc/scout và preview trên Steam Windows 27.1.1, save ngày 01/11/2028 với 36.897 cầu thủ. Không thay đổi cầu thủ trong game trong lượt kiểm chứng. Luồng ghi thuộc tính/CA/PA được kiểm tra bằng bộ nhớ giả; chưa xác minh ghi, lưu và tải lại save thật, Game Pass hoặc macOS.

Full suite có sáu lỗi cũng tái hiện trên mã nguồn gốc v1.5.6 ở máy này: một kiểm thử native RNG và năm kiểm thử layout/DPI. Không bỏ hoặc nới các kiểm thử đó.

## Workspace v4

Topbar có bốn nhóm: Cầu thủ (Danh sách, Squad Builder), Câu lạc bộ (CLB, Nhân sự, Chấn thương), Quốc gia (Quốc gia, Sân vận động, Thành phố), Giải đấu (Giải đấu, Giải thưởng, Trọng tài, Chấn thương). Chấn thương dùng chung một danh mục.

Sidebar hồ sơ gom sáu nhóm thao tác. Thông tin chung có Tổng quan, Thuộc tính, Chỉ số ẩn & Tính cách, Tình trạng, Vị trí & Vai trò và Ghi chú. Make Wonderkid ở Phát triển cầu thủ và nút trên header; Potential Scout/So sánh ở Phân tích & Tuyển trạch. Ghi chú lưu trên máy theo ID cầu thủ qua Save; không ghi vào save FM. Tình trạng hiển thị đúng thang reader 0–10.000, không theo số mẫu trong ảnh.

Nếu Save báo lỗi nhập liệu, trang và giá trị chưa lưu được giữ để sửa lại; không đóng trang bằng lựa chọn Save khi còn thay đổi chưa lưu. Discard vẫn loại bỏ bản nháp theo yêu cầu.

## Screens v5

Tổng quan: hồ sơ nhanh, thuộc tính dùng chung với tab Thuộc tính, form cá nhân trong mục mở rộng. Tab Chỉ số ẩn & Tính cách riêng; Tình trạng có giá trị gốc, phần trăm và danh sách chấn thương/không thể thi đấu; Vị trí & Vai trò tách độ quen 1–20 khỏi điểm role. Ghi chú có đếm ký tự.

Traits: tìm tiếng Việt/Anh, nhóm nội dung, lọc mục đang chọn và tóm tắt lựa chọn. Bỏ chọn chỉ tác động các mục đang hiện. Traits thủ công dùng chung bản nháp với Make Wonderkid; không có hai bộ ghi độc lập. Make Wonderkid đưa giải thích dài vào mục mở rộng; Potential Scout phân biệt chưa chạy, chưa có ứng viên và chưa thể dự phóng.

Danh sách thực thể có tiêu đề, bộ đếm, trạng thái tải/rỗng/lỗi. Form CLB, Quốc gia, Sân vận động, Thành phố, Trọng tài và các nhóm luật giải đấu co giãn theo chiều rộng. Các trường, bộ đọc và giới hạn chỉnh sửa của game giữ theo reader hiện có. Chưa xác minh thao tác ghi/lưu/tải lại save thật trên bản này.



## Layout v7 và chỉnh sửa qua thẻ
Squad Builder dùng ba vùng thiết lập / sân / ứng viên khi đủ rộng, tự xuống hàng khi thu nhỏ. Menu hiện tại được giữ nguyên. Trong Tổng quan cầu thủ, rê chuột hoặc Tab vào thẻ Thông tin cá nhân, Tình trạng, Thói quen thi đấu, Tính cách để hiện bút chì; bấm hoặc Enter/Space để mở editor hiện có. Các chỉnh sửa cầu thủ vẫn chỉ ghi qua Save chung.
Nguồn chiến thuật → Thư viện cộng đồng: FMBase đọc danh mục file như trước; phần tài liệu cộng đồng cho lưu link FMBase/Reddit/YouTube, phiên bản và sơ đồ đã đối chiếu trên máy. Bài/video không được coi là tactics đã giải mã, không tự nhập role/chỉ dẫn. File thư viện: LocalAppData/FM27Editor/tactic-references.json.

## Tổng quan v8 (ảnh 01/02/05)
Bản build: `output/FM27Editor-Shinryo-20261201-v8/FM27Editor-Shinryo.exe` (không đè bản ForkPreview). Header: ô RCA xanh lá, CA xanh dương, PA tím; Chiều cao · Chân thuận · Tính cách; vị trí nằm ở dòng phụ đề. Cân nặng chưa hiển thị vì chưa có bộ đọc.
Tổng quan hai hàng: Thông tin cá nhân · Thuộc tính nổi bật (6 chỉ số cao nhất mỗi nhóm, chỉ đọc, theo bản nháp) · Trạng thái thi đấu (vòng Thể lực/Cảm giác bóng, số chấn thương/án không thể thi đấu); Tính cách & Danh tiếng · Vai trò phù hợp · Ghi chú. Sửa thuộc tính ở tab Năng lực & Thuộc tính. Chỉ số tính cách chưa có giá trị hiện "—".
Thanh dưới: Hoàn tác mở lịch sử chỉnh sửa; Đặt lại bỏ bản nháp của cầu thủ đang mở; Áp dụng là Save chung. Phục hồi thể lực chỉ đưa vào bản nháp. Ô 1–20 là viên màu: 1–5 xám, 6–10 vàng, 11–15 xanh dương, 16–20 xanh lá. Chân thuận "Cả hai" khi hai chân cùng ≥ 15 và lệch ≤ 2 — quy ước của tool.
Kiểm thử headless: 432/433 test App đạt; lỗi còn lại là RedesignNavigationTests mô tả bố cục rail cũ, có từ trước đợt này. Chưa kiểm tra cửa sổ native hay ghi/Continue trên save thật.


## Trạng thái thi đấu v9 (ảnh 04)
Bản build: `output/FM27Editor-Shinryo-20261201-v9/FM27Editor-Shinryo.exe`. Bảng Thể trạng & Phong độ: Thể lực, Cảm giác bóng (0–10.000 = 0–100%), Mệt mỏi tích lũy, Tinh thần (0–20), có giá trị game, hiển thị, phạm vi, ghi chú. Thao tác nhanh chỉ đưa vào bản nháp: Phục hồi thể trạng, Khích lệ tinh thần, Phục hồi toàn diện; bấm Áp dụng để ghi. Chấn thương và Không thể thi đấu hiện cạnh nhau. Hạnh phúc và Hài lòng thời gian thi đấu chưa có bộ đọc nên không hiển thị. Trang này cần kết nối game nên chưa render được trong test headless.

## Thói quen thi đấu v10 (ảnh 03)
Bản build: `output/FM27Editor-Shinryo-20261201-v10/FM27Editor-Shinryo.exe`. Bộ lọc: tìm kiếm, trạng thái (Tất cả/Đang sở hữu/Chưa sở hữu/Đề xuất/Nên loại bỏ/Xung đột), vị trí, vai trò, phong cách, nhóm. Mỗi thói quen có nhãn nhóm và nhãn đánh giá. Khung Đánh giá & Gợi ý: điểm phù hợp vai trò (ước tính của tool, cập nhật theo bản nháp), điểm mạnh, nút + để thêm thói quen đề xuất, lưu ý, danh sách Thêm/Bỏ so với game. Đề xuất lấy từ quy tắc Make Wonderkid; Nên loại bỏ và Xung đột lấy từ quy tắc Squad Builder. Không có % phù hợp cho từng thói quen vì không có nguồn dữ liệu. Trang cần kết nối game nên chưa render trong test headless.

## Hồ sơ & Quan hệ v11 (ảnh 06–10)
Bản build: `output/FM27Editor-Shinryo-20261201-v11/FM27Editor-Shinryo.exe`. Năm tab con như ảnh: Cá nhân · Quốc tịch & Đăng ký (giấy phép lao động) · Ngôn ngữ · Quan hệ · Sự nghiệp (định hướng nghề nghiệp cạnh Ghi chú nội bộ). Tab cấp hai ở Năng lực, Hồ sơ, Hợp đồng dùng kiểu chữ gạch chân. Nội dung từng tab vẫn là editor cũ, chưa chia lại thành các thẻ như ảnh.

## Báo cáo tuyển trạch v12 (ảnh 12)
Bản build: `output/FM27Editor-Shinryo-20261201-v12/FM27Editor-Shinryo.exe`. Tab đầu của Phân tích & Tuyển trạch. Chọn vị trí/vai trò/phong cách. Ô: điểm vai trò (ước tính), CA/PA và dư địa, hạng CA theo vị trí và theo cùng tuổi trong dữ liệu đã tải (chỉ tính cầu thủ có độ quen ≥ 15). Hồ sơ năng lực theo vai trò, điểm mạnh (thuộc tính chính ≥ 15), hạn chế (< 11), giá chào bán/lương, 5 cầu thủ tương đồng (bấm để mở). Không hiện các số trong ảnh không có nguồn: năng lực x/100, rủi ro tuyển, giá trị ước tính.

## Dự báo tiềm năng v13 (ảnh 13)
Bản build: `output/FM27Editor-Shinryo-20261201-v13/FM27Editor-Shinryo.exe`. Tab đầu của Phát triển cầu thủ: CA/PA/RCA, dư địa và % đã đạt trần PA; yếu tố liên quan (chuyên nghiệp, tham vọng, quyết tâm, thể lực tự nhiên, khả năng chấn thương); bảng thuộc tính theo vai trò hiện tại → dự kiến (phép chiếu Potential Scout) và thay đổi. Không vẽ biểu đồ CA theo tuổi vì không có mô hình/lịch sử làm nguồn.

## QA UX v14
Bản build: `output/FM27Editor-Shinryo-20261201-v14/FM27Editor-Shinryo.exe`. Đặt lại hỏi Lưu/Bỏ/Hủy trước khi bỏ bản nháp. Hoàn tác… mở lịch sử (tắt khi chưa tải game). Thao tác nhanh báo đã đưa vào bản nháp. Thẻ Ghi chú ở Tổng quan cập nhật theo bản nháp. Sửa chữ bị bóp mất ở 900px (Phát triển, Báo cáo tuyển trạch). Test QA render 900–1500px, giao diện tối và sáng.

## Điều hướng v15
Bản build: `output/FM27Editor-Shinryo-20261201-v15/FM27Editor-Shinryo.exe`. Hàng chính: Cầu thủ · Câu lạc bộ · Quốc gia · Giải đấu · Squad Builder. Cầu thủ và Squad Builder không còn hàng con. Bỏ nút Quay lại; nút Home trên thanh công cụ vẫn về danh sách.

## Tìm kiếm & lọc v16
Bản build: `output/FM27Editor-Shinryo-20261201-v16/FM27Editor-Shinryo.exe`. Ô tìm kiếm: gõ tên/ID/CLB/quốc tịch theo bất kỳ thứ tự (không cần dấu). Cú pháp nhanh: mã vị trí (gk, dc, dl, dr, dm, mc, amc, aml, amr, st, fb…), u21, ca>150, pa>=170, tuổi<23, ca150-170. Ví dụ: `st u21 ca>140 arsenal`. Hàng lọc nhanh: Quốc tịch, CLB (gõ để chọn), Vị trí, Tuổi/CA/PA từ–đến. Lọc nâng cao… và Đặt lại nằm cạnh ô tìm kiếm. Hàng lọc dùng chung bộ lọc với hộp thoại nâng cao và bộ lọc mẫu.

## v17 (góp ý sau khi test thật)
Bản build: `output/FM27Editor-Shinryo-20261201-v17/FM27Editor-Shinryo.exe`. Sửa ô CA bị ghi nhầm PA. Lề hai bên 20px. Bấm thuộc tính ở Tổng quan để nhảy tới ô sửa. Thói quen: bộ lọc trạng thái nằm trong thẻ Bộ lọc, % phù hợp theo thuộc tính liên quan, đề xuất theo nhóm vai trò (không gợi ý thói quen kiến thiết cho tiền đạo). Potential Scout tự chạy. Báo cáo tuyển trạch: So sánh vai trò (vai trò hợp nhất, điểm yếu, traits nên thêm) và Hợp lối chơi. Tab con không bị đẩy về đầu khi trang dựng lại. Quốc tịch & Đăng ký: số trận/bàn quốc tế và đội trẻ, giấy phép lao động. Tool chưa đọc được tactics đang dùng trong save.

## v18 Tạo chỉ số & Công cụ
Bản build: `output/FM27Editor-Shinryo-20261201-v18/FM27Editor-Shinryo.exe`. Năng lực & Thuộc tính → Thuộc tính có thanh Tạo chỉ số: Thiết lập… (CA từ–đến, PA mặc định giữ nguyên, vị trí, vai trò, phong cách, phối traits), Random (bấm liên tục, mỗi lần một phương án vào bản nháp), Giống huyền thoại… (tìm trong 417 huyền thoại; chép thuộc tính, vị trí, tính cách, CA/PA; không đổi chiều cao, ngoại hình, traits). Nút trên header đổi thành "Tạo chỉ số". Potential Scout có bảng Giống huyền thoại nào. Trang Công cụ chia thẻ theo nhóm; Thiết lập nhanh ở Đội hình CLB rộng hơn.

## v19 Squad Builder, Tactics Rating, hướng dẫn lần đầu
Bản build: `output/FM27Editor-Shinryo-20261201-v19/FM27Editor-Shinryo.exe`. Squad Builder: gõ để tìm CLB; bộ lọc ứng viên (tên/CLB, tuổi ≤, CA ≥, PA ≥); Yêu cầu vị trí chia Thuộc tính chính / phụ / lối chơi kèm chỉ số ứng viên; Phân tích ứng viên có tiêu đề, điểm, cột Điểm mạnh / Cần lưu ý. Đội của tôi: chọn CLB và đọc chỉ dẫn tactics; sơ đồ/vai trò đang dùng chưa đọc được từ save nên chọn tay. Tactics Rating (menu chính): tự xếp đội hình mạnh nhất theo sơ đồ và lối chơi, chấm phòng ngự / tuyến giữa / tấn công / hợp lối chơi / chiều sâu, so với đội khác, gợi ý lối chơi và sơ đồ hợp nhất. Công cụ trong game đổi tên thành Điều chỉnh Wonderkid Academy. Lần đầu mở app có hướng dẫn 5 bước (F1 để xem lại). Nội dung tối đa 1920px, canh giữa trên màn 2K–4K.
