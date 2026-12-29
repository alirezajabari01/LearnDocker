"use strict";

(() => {
  const button = document.getElementById("enable-browser-notifications");
  const status = document.getElementById("browser-notification-status");
  const seen = new Set();
  let initialized = false;
  let active = false;

  if (!("Notification" in window) || !window.isSecureContext) {
    button.disabled = true;
    status.textContent = "اعلان مرورگر پشتیبانی نمی‌شود؛ صفحه را در مرورگر دسکتاپ با localhost یا HTTPS باز کنید.";
    return;
  }

  async function poll() {
    if (Notification.permission !== "granted") {
      active = false;
      button.disabled = false;
      status.textContent = "مجوز اعلان مرورگر لغو شده است؛ از تنظیمات سایت اجازه بدهید.";
      return;
    }

    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 10000);
    try {
      const response = await fetch(endpoints.notifications, {
        signal: controller.signal, cache: "no-store"
      });
      if (!response.ok) throw new Error("HTTP " + response.status);
      const items = await response.json();
      if (!Array.isArray(items) || items.some(item => !Number.isInteger(item.id))) {
        throw new Error("ساختار پاسخ اعلان‌ها معتبر نیست.");
      }

      // The first successful read is a baseline; old notifications are not displayed.
      for (const item of items) {
        if (seen.has(item.id)) continue;
        if (initialized) {
          const notification = new Notification(item.title, {
            body: item.text, tag: "dejban-notification-" + item.id, lang: "fa", dir: "rtl"
          });
          notification.onclick = () => {
            window.focus();
            document.getElementById("notifications").scrollIntoView({ behavior: "smooth" });
            notification.close();
          };
          notification.onerror = () => {
            status.textContent = "نمایش اعلان ناموفق بود؛ مجوز مرورگر و تنظیمات اعلان سیستم‌عامل را بررسی کنید.";
          };
        }
        seen.add(item.id);
      }
      initialized = true;
      status.textContent = "فعال است؛ اعلان‌های جدید هر ۵ ثانیه بررسی می‌شوند. صفحه را باز نگه دارید.";
    } catch (error) {
      status.textContent = "خطا در بررسی یا نمایش اعلان: " + error.message + "؛ بررسی ۵ ثانیهٔ دیگر تکرار می‌شود.";
    } finally {
      clearTimeout(timeout);
      if (active) setTimeout(poll, 5000);
    }
  }

  button.addEventListener("click", async () => {
    if (active) return;
    button.disabled = true;
    try {
      // Browsers require this request to follow a user click.
      const permission = await Notification.requestPermission();
      if (permission !== "granted") {
        status.textContent = permission === "denied"
          ? "مجوز رد شده است؛ از تنظیمات سایت در مرورگر اجازهٔ اعلان بدهید."
          : "اجازه‌ای داده نشد؛ برای فعال‌سازی دوباره روی دکمه کلیک کنید.";
        return;
      }
      active = true;
      await poll();
    } catch (error) {
      status.textContent = "فعال‌سازی اعلان ناموفق بود: " + error.message;
    } finally {
      button.disabled = active;
    }
  });
})();
