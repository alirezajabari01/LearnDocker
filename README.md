# LearnDocker — دژبان

پروژهٔ آموزشی شامل سه سرویس مستقل ASP.NET Core با .NET 10، SQL Server، Docker و RabbitMQ.

- PersonnelService: ثبت و دریافت پرسنل؛ پورت 5102.
- MissionService: ثبت مأموریت پس از بررسی پرسنل؛ پورت 5101.
- NotificationService: دریافت پیام مأموریت جدید و ذخیرهٔ اعلان؛ پورت 5103.
- Frontend: رابط HTML، CSS و JavaScript برای تست دستی APIها.

هر سرویس دیتابیس مستقل دارد. SQL Server و RabbitMQ در کانتینر اجرا می‌شوند.
رمزها از متغیرهای محیطی SQL_PASSWORD و RABBITMQ_DEFAULT_PASS دریافت می‌شوند؛ در مخزن قرار نمی‌گیرند.

پیش از اجرای نسخهٔ جدید، Migrationها باید اعمال شوند.
راهنمای راه‌اندازی و آزمایش ارسال پیام: [RABBITMQ.md](RABBITMQ.md).
