# HLTPlay

Client Windows để vài người bạn chơi **Age of Empires 1 (Rise of Rome)** với nhau qua mạng LAN ảo, và **chơi tiếp được trận đang dở** khi có người rớt mạng hay văng game.

*A small Windows client to play Age of Empires 1 (Rise of Rome) with friends over a virtual LAN, and to continue a match after a crash or a lost connection. The interface is in Vietnamese; code comments and most of the notes in `docs/` are in English.*

![Phòng chờ](docs/client.png)

**Tải bản chạy sẵn:** https://hieulaptop.host/aoe/

## Làm được gì
- Tạo phòng, mời bạn trong nhóm, bấm Bắt đầu là game trên mọi máy tự mở và vào chung một phòng.
- Đội và màu theo chỗ ngồi: đội 1 màu 1 đến 4, đội 2 màu 5 đến 8.
- Tự lưu mỗi 30 giây và lưu ngay khi có người rớt. Cả phòng nạp lại đúng lúc đó rồi đánh tiếp.
- Bản HD và bản R2R chơi chung được khi cùng bộ dữ liệu quân.
- Thống kê sau trận, lịch sử đấu.
- Bấm X thì client xuống khay hệ thống, vẫn ở trong nhóm và nhận lời mời. Đổi được trong Cài đặt.
- Mạng LAN ảo dùng ZeroTier, vào nhóm bằng một mã ngắn. Dùng LAN thật hay mạng ảo khác cũng được.

## Cần có
- Windows 10 hoặc 11.
- Bản Age of Empires: Rise of Rome của bạn (HD 0.5 hoặc R2R). **Trong repo này không có file nào của game.** Bản Definitive Edition không dùng được.

## Client làm gì trên máy bạn
- **Không sửa file game.** Phần lưu và nạp trận được đưa vào bộ nhớ của game do chính client mở, tắt game là hết.
- Quyền quản trị chỉ hỏi khi bạn bấm cài mạng của nhóm, hoặc bấm sửa mục thiếu trong Cài đặt (DirectPlay, tường lửa). Ai đã có mạng của nhóm từ bản 0.2.8 trở về trước thì được hỏi một lần khi mở bản mới.
- ZeroTier được tải từ trang của ZeroTier, đúng mã SHA-256 ghi trong code mới cài. Đi cùng là dịch vụ Windows nhỏ `DeCheLanPath`, chạy quyền hệ thống và chỉ bật khi cần: nó gắn địa chỉ cho card mạng của nhóm, và cho gói tin đi vòng qua máy một người trong phòng khi hai máy nối trực tiếp bị chậm. Bấm "Gỡ mạng của nhóm" thì dịch vụ này được gỡ theo.
- Client hỏi `hieulaptop.host/aoe/version.json` để biết có bản mới. Bản cập nhật phải đúng chữ ký mới được thay vào.
- Kết quả trận chỉ nằm trên máy bạn. Chỉ khi bạn tự dán link của nhóm thì trận 4v4 mới được gửi tới trang đó.
- Ai có mã nhóm thì chung mạng LAN với máy bạn, nên chỉ gửi mã cho người quen.

## Tự biên dịch
Không cần cài gì thêm, dùng trình biên dịch C# có sẵn trong Windows (.NET Framework 4):

```
build.cmd
```

Ra file `build\DeCheLAN.exe` (tên cũ của chương trình). Kiểm tra phần lõi, không cần game:

```
tests\core\run.cmd
```

## Mã nguồn
| Thư mục | Nội dung |
|---|---|
| `src/core` | Phòng, vào trận, chơi tiếp, cập nhật |
| `src/game` | Mở và điều khiển game, tự lưu, nạp trận |
| `src/net` | Kết nối giữa các máy trong phòng |
| `src/vlan` | Mạng LAN ảo (ZeroTier) |
| `src/setup` | Kiểm tra máy, thư mục game, bản lưu |
| `src/ui` | Giao diện WPF |

`docs/FLOWS.md` mô tả các bước vào trận và chơi tiếp, `docs/FACTS.md` ghi những gì đã đo được về game. Code dùng C# 5 để biên dịch được bằng trình có sẵn của Windows.

Ngôn ngữ nằm trong `src/lang/` (`vi.json`, `en.json`), mỗi dòng một câu: bên trái là câu trong chương trình, bên phải là chữ hiện ra. Thêm ngôn ngữ thì thêm một file, ví dụ `de.json`. `py tests/lang/check.py` cho biết file nào còn thiếu câu.

## Giấy phép
[MIT](LICENSE).

Dự án của người chơi, không liên quan tới Microsoft. Age of Empires là nhãn hiệu của Microsoft Corporation.
