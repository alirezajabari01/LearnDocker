# ثبت اعلان از طریق RabbitMQ

ثبت مأموریت همان API قبلی است. پس از ذخیره، کار پس‌زمینهٔ MissionService هر دو ثانیه
مأموریت‌های ارسال‌نشده را می‌خواند و در صف `dejban.mission-created` منتشر می‌کند.
NotificationService پیام را ذخیره می‌کند و سپس تأیید دریافت می‌فرستد.
پیام‌ها پایدار و صف durable است. تأیید انتشار RabbitMQ قبل از علامت‌گذاری ارسال انجام می‌شود.
شناسهٔ مأموریت در NotificationDb ایندکس یکتا دارد تا تحویل دوباره، اعلان تکراری نسازد.
دو دیتابیس به یکدیگر دسترسی ندارند.

قطع RabbitMQ مانع ثبت مأموریت نمی‌شود؛ ارسال پس از اتصال مجدد تکرار خواهد شد.
اعلان ممکن است چند ثانیه بعد از پاسخ ثبت مأموریت دیده شود.
مأموریت‌های قدیمی هنگام Migration ارسال‌شده علامت می‌خورند تا اعلان گذشته ساخته نشود.
پیام نامعتبر با ثبت خطا رد می‌شود؛ خطای ذخیرهٔ دیتابیس باعث تلاش مجدد می‌شود.

## راه‌اندازی مرحله‌ای

این تغییرات هنوز روی کانتینرها یا دیتابیس اجرا نشده‌اند.
در همان ترمینالی کار کنید که متغیرهای `SQL_PASSWORD` و `RABBITMQ_DEFAULT_PASS` را دارد؛
رمز RabbitMQ باید همان رمز اولیهٔ والیوم فعلی باشد.

ابتدا سرویس‌های قبلی را متوقف کنید:

```powershell
docker compose stop mission notification
```

دو Migration جدید را با اتصال SQL داکری اعمال کنید:

```powershell
$previousConnection = $env:ConnectionStrings__Database
try {
    foreach ($service in @('MissionService', 'NotificationService')) {
        $connection = [System.Data.Common.DbConnectionStringBuilder]::new()
        $connection['Server'] = '127.0.0.1,14330'
        $connection['Database'] = $service.Replace('Service', 'Db')
        $connection['User ID'] = 'sa'
        $connection['Password'] = $env:SQL_PASSWORD
        $connection['Encrypt'] = 'True'
        $connection['TrustServerCertificate'] = 'True'
        $env:ConnectionStrings__Database = $connection.ConnectionString
        dotnet ef database update --project $service
        if ($LASTEXITCODE -ne 0) { throw 'Migration failed' }
    }
}
finally {
    $env:ConnectionStrings__Database = $previousConnection
}
```

کانتینر RabbitMQ قبلاً با docker run ساخته شده است.
برای واگذاری مدیریت آن به کامپوز، فقط کانتینر قبلی را حذف کنید؛ والیوم را حذف نکنید:

```powershell
docker stop dejban-rabbitmq
docker rm dejban-rabbitmq
docker compose up --build -d
```

کامپوز همان hostname و والیوم `dejban-rabbitmq-data` را استفاده می‌کند.
اگر روی سیستم تازه اجرا می‌کنید، این والیوم را ابتدا با
`docker volume create dejban-rabbitmq-data` بسازید.

## تست دستی

1. در رابط فعلی یک مأموریت با شناسهٔ پرسنل معتبر ثبت کنید.
2. چند ثانیه بعد فهرست اعلان‌ها را دریافت کنید؛ یک اعلان با SourceMissionId همان مأموریت می‌بینید.
3. با `docker compose stop notification` مصرف‌کننده را متوقف و مأموریت دیگری ثبت کنید.
   پیام باید در صف پنل RabbitMQ منتظر بماند.
4. با `docker compose start notification` مصرف‌کننده را روشن کنید؛ اعلان باید ثبت و صف خالی شود.
5. RabbitMQ را با `docker compose stop rabbitmq` متوقف و مأموریت دیگری ثبت کنید.
   پس از `docker compose start rabbitmq` اعلان باید با تأخیر برسد.
6. برای بررسی تحویل تکراری، در پنل RabbitMQ همان JSON را دوباره به صف منتشر کنید:
   `{"missionId": ID, "title": "test", "description": "test"}`.
   به‌جای ID شناسهٔ مأموریت مرحلهٔ اول را بگذارید؛ تعداد اعلان‌های آن نباید بیشتر شود.

لاگ‌ها:

```powershell
docker compose logs --tail 50 mission notification
```

این مرحله فقط اعلان «مأموریت جدید» را اضافه می‌کند؛ API ویرایش مأموریت نداریم.
کتابخانه: [RabbitMQ .NET client](https://www.rabbitmq.com/client-libraries/dotnet-api-guide).
