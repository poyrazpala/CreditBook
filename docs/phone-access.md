# Telefondan erişim

Telefonunuzun tarayıcısı, bilgisayarınızdaki PocketFull defterine yerel ağ üzerinden bağlanır.
İkinci bir veri kopyası, bulut hesabı veya senkronizasyon yoktur: telefondan girilen kayıt doğrudan
bilgisayardaki deftere yazılır ve masaüstü ekranı kendini yeniler.

Sunucu yalnız bu bilgisayardan, özel ağlardan (10.x, 172.16–31.x, 192.168.x), 169.254.x ve Tailscale (100.64/10) adreslerinden gelen istekleri kabul eder; diğerleri reddedilir.

## Kurulum

1. Bilgisayar ve telefon aynı Wi-Fi ağında olsun.
2. PocketFull'ta üst çubuktaki **Telefon** düğmesine, ardından **Telefon erişimini aç** düğmesine
   basın. Erişim varsayılan olarak kapalıdır; tercihiniz sonraki açılışlarda korunur. Açıkken
   düğmede yeşil nokta görünür.
3. İlk açılışta işletim sisteminiz gelen bağlantılar için izin sorabilir. Yalnız özel/ev-iş
   ağında izin verin. PocketFull 47800 numaralı bağlantı noktasını kullanır.
4. Telefonun ne yapabileceğini **Bu telefon kayıt girebilsin** kutusuyla seçin. Kutu boşsa telefon
   yalnız görüntüler.
5. Telefonun kamerasıyla QR kodu okutun; okutamıyorsanız penceredeki adresi tarayıcıya yazın ve
   8 haneli kodu girin. Kod 5 dakika geçerlidir, bir kez kullanılır ve 5 yanlış denemede iptal olur.
6. Telefona bir ad verip **Eşleş**'e basın. Eşleşme 180 gün sürer.

Birden fazla ağ adresi görünüyorsa telefonun bulunduğu ağa ait olanı seçin.

## Sertifika uyarısı

Bağlantı HTTPS ile şifrelenir. Sertifikayı bilgisayarınız kendisi ürettiği için telefon ilk
açılışta onu tanımaz ve uyarır. Devam etmeden önce uyarıdaki sertifika ayrıntılarında görünen
SHA-256 parmak izini Telefon penceresindekiyle karşılaştırın. Aynı değilse devam etmeyin.

- **iPhone (Safari):** "Bu Bağlantı Gizli Değil" → **Ayrıntıları Göster** → **bu web sitesini
  ziyaret et** → onaylayın.
- **Android (Chrome):** "Bağlantınız gizli değil" → **Gelişmiş** → **… sitesine ilerle
  (güvenli değil)**. Parmak izi, adres çubuğundaki uyarı simgesinden sertifika ayrıntılarında
  görülür.

Sertifika ilk açılışta üretilir, sonra hep aynısı kullanılır ve 825 gün geçerlidir (Apple
cihazlarının sunucu sertifikaları için üst sınırı). Süresi dolunca yenisi üretilir ve telefon bir
kez daha uyarır.

## Ana ekrana ekleme

- **iPhone:** Safari'de sayfayı açın → Paylaş düğmesi → **Ana Ekrana Ekle**.
- **Android:** Chrome menüsü (⋮) → **Ana ekrana ekle**.

iPhone'da ana ekrandan açılan sayfa Safari'den ayrı bir oturum tutabilir; kod isterse
bilgisayardan yeni kod alıp bir kez daha eşleştirin ve eski cihazın bağlantısını kesin. Kendinden
imzalı sertifikayla bazı telefonlar ana ekran sayfasını tam ekran açmayabilir; bu durumda
tarayıcıdan kullanın.

## Evden erişim: Tailscale

Dükkân ağının dışından erişmek için bilgisayara ve telefona [Tailscale](https://tailscale.com)
kurup aynı hesapla giriş yapın. Telefon penceresinde "Tailscale" olarak işaretli 100.x adresini
(veya bilgisayarın `*.ts.net` adını) kullanın. Her adres için telefon ayrı ayrı eşleştirilir.

**Modemde port yönlendirme yapmayın.** Defterinizi internete açmak parola deneme ve saldırı
riski doğurur; bu özellik bunun için tasarlanmadı.

## Cihazları yönetme

Telefon penceresindeki listede her telefonun adı, izni, eklenme ve son görülme zamanı durur.
**Bağlantıyı kes** denen telefon bir sonraki isteğinde erişimini kaybeder. Telefon kaybolursa
hemen bağlantısını kesin.

Veritabanının yanında iki dosya oluşur:

- `pocketfull.db.phones.json`: açık/kapalı tercihi ve eşleşmiş telefonlar. Cihaz anahtarının
  kendisi değil, yalnız SHA-256 özeti saklanır.
- `pocketfull.db.phone.pfx`: sertifika ve özel anahtarı. Kimseyle paylaşmayın. Silerseniz yenisi
  üretilir.

Bu dosyalar yedeklere girmez; yeni bilgisayarda telefonları yeniden eşleştirin.

## Sınırlar

- Bilgisayar kapalıysa, uykudaysa veya PocketFull çalışmıyorsa telefon erişemez.
- Telefon çevrimdışı kayıt tutmaz.
- Başarılı kayıtta telefonda "Kaydedildi" yazar. Bağlantı kayıt sırasında koparsa telefon kaydı
  kendiliğinden yeniden göndermez; hesap yeniden yüklenene kadar kayıt düğmeleri kapalı kalır.
  Tekrar girmeden önce kaydın işlenip işlenmediğini kontrol edin.
- Form açıkken bilgisayarda geri yükleme yapılır veya PocketFull yeniden başlarsa o kayıt
  reddedilir ("kaydedilmedi") ve hesap yeniden yüklenir.
- "Kapat", yalnız borcun kalanı ekranda görülenle aynıysa tahsil eder.
- Telefondan ve masaüstünden girilen tek bir tutar en fazla 999.999.999,99 ₺ olabilir.
- Bilgisayarda geri yükleme sürerken telefon istekleri geçici olarak reddedilir.
- Telefondan müşteri eklenir, borç ve tahsilat girilir, borç kapatılır/iptal edilir, vade
  değiştirilir ve tahsilat geri alınır. Müşteri düzenleme, yakın bağlama, ekstre ve yedekleme
  yalnız bilgisayardadır.
