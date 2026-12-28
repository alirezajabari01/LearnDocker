"use strict";

const endpoints = {
  personnel: "http://localhost:5102/api/personnel",
  missions: "http://localhost:5101/api/missions",
  notifications: "http://localhost:5103/api/notifications"
};

async function request(service, method, suffix = "", body) {
  const section = document.getElementById(service);
  const result = section.querySelector(".result");
  const status = section.querySelector(".status");
  const output = section.querySelector(".response");
  const url = endpoints[service] + suffix;
  const buttons = section.querySelectorAll("button");
  buttons.forEach(button => button.disabled = true);
  result.className = "result";
  status.textContent = "در حال ارسال درخواست…";
  output.textContent = method + " " + url;
  let httpStatus;
  try {
    const options = { method };
    if (body !== undefined) {
      options.headers = { "Content-Type": "application/json" };
      options.body = JSON.stringify(body);
    }
    const response = await fetch(url, options);
    httpStatus = response.status;
    const text = await response.text();
    let formatted = text || "(پاسخ خالی)";
    try { formatted = JSON.stringify(JSON.parse(text), null, 2); } catch { /* Preserve non-JSON responses. */ }
    result.className = "result " + (response.ok ? "success" : "error");
    status.textContent = (response.ok ? "موفق" : "ناموفق") + " | HTTP " + response.status;
    output.textContent = method + " " + url + "\n\n" + formatted;
  } catch (error) {
    result.className = "result error";
    status.textContent = "ناموفق | " + (httpStatus ? "HTTP " + httpStatus : "کد HTTP دریافت نشد");
    output.textContent = method + " " + url + "\n\nخطای ارتباط: " + error.message +
      "\nاجرای سرویس و تنظیمات CORS را بررسی کنید.";
  } finally {
    buttons.forEach(button => button.disabled = false);
  }
}

document.querySelectorAll("[data-create]").forEach(form => {
  form.addEventListener("submit", event => {
    event.preventDefault();
    const body = Object.fromEntries(new FormData(form));
    if ("personnelId" in body) body.personnelId = Number(body.personnelId);
    request(form.dataset.create, "POST", "", body);
  });
});

document.querySelectorAll("[data-detail]").forEach(form => {
  form.addEventListener("submit", event => {
    event.preventDefault();
    request(form.dataset.detail, "GET", "/" + Number(new FormData(form).get("id")));
  });
});

document.querySelectorAll("[data-list]").forEach(button => {
  button.addEventListener("click", () => request(button.dataset.list, "GET"));
});
