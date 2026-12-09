/* ============================================================================
 * HRM Pro — OpenStreetMap + Leaflet Geofencing & Live Mobile/Webcam Selfie
 * ========================================================================== */
(function () {
  "use strict";

  const maps = new Map();       // elId -> { map, marker, circle, extraLayers }
  const streams = new Map();    // videoId -> MediaStream

  function makePinIcon(color, pulse) {
    const ring = pulse
      ? `<span style="position:absolute;inset:-6px;border-radius:999px;background:${color};opacity:.26;animation:hrmPulse 1.8s infinite;"></span>`
      : "";
    return window.L.divIcon({
      className: "hrm-leaflet-pin",
      iconSize: [22, 22],
      iconAnchor: [11, 11],
      html: `<div style="position:relative;width:22px;height:22px;display:flex;align-items:center;justify-content:center;">
               ${ring}
               <span style="width:14px;height:14px;border-radius:999px;background:${color};border:3px solid #fff;box-shadow:0 2px 8px rgba(15,23,42,.45);display:block;position:relative;"></span>
             </div>`
    });
  }

  function addOsmTile(map) {
    window.L.tileLayer("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png", {
      maxZoom: 19,
      attribution: "&copy; OpenStreetMap"
    }).addTo(map);
  }

  function destroyMap(elId) {
    const entry = maps.get(elId);
    if (entry && entry.map) {
      try { entry.map.remove(); } catch (_) {}
    }
    maps.delete(elId);
  }

  function ensureLeaflet() {
    if (!window.L) throw new Error("کتابخانهٔ نقشه (Leaflet) بارگذاری نشده است.");
  }

  // ── 1. Geolocation API ────────────────────────────────────────────────────
  function getCurrentPosition() {
    return new Promise((resolve) => {
      if (!navigator.geolocation) {
        resolve({ ok: false, error: "مرورگر شما از موقعیت‌یاب (GPS) پشتیبانی نمی‌کند." });
        return;
      }
      if (!window.isSecureContext && location.hostname !== "localhost" && location.hostname !== "127.0.0.1") {
        resolve({ ok: false, error: "برای دسترسی به GPS و دوربین در موبایل، سامانه باید روی HTTPS باز شود." });
        return;
      }
      navigator.geolocation.getCurrentPosition(
        (pos) => {
          resolve({
            ok: true,
            latitude: Number(pos.coords.latitude.toFixed(6)),
            longitude: Number(pos.coords.longitude.toFixed(6)),
            accuracy: Math.round(pos.coords.accuracy || 0)
          });
        },
        (err) => {
          let msg = "دریافت موقعیت مکانی ناموفق بود.";
          if (err.code === 1) msg = "دسترسی به موقعیت مکانی (Location) رد شد؛ لطفاً از تنظیمات مرورگر اجازه دهید.";
          else if (err.code === 2) msg = "سیگنال GPS در دسترس نیست؛ لطفاً Location گوشی/سیستم را روشن کنید.";
          else if (err.code === 3) msg = "زمان دریافت موقعیت مکانی به پایان رسید؛ دوباره تلاش کنید.";
          resolve({ ok: false, error: msg });
        },
        { enableHighAccuracy: true, timeout: 14000, maximumAge: 5000 }
      );
    });
  }

  // ── 2. Manager Geofence Picker Map ────────────────────────────────────────
  function initPickerMap(elId, lat, lng, radius, dotNetRef) {
    try {
      ensureLeaflet();
      const el = document.getElementById(elId);
      if (!el) return false;
      destroyMap(elId);

      const safeLat = (typeof lat === "number" && !isNaN(lat) && lat !== 0) ? lat : 35.7219;
      const safeLng = (typeof lng === "number" && !isNaN(lng) && lng !== 0) ? lng : 51.3347;
      const safeRad = Math.max(5, Number(radius) || 150);

      const map = window.L.map(el, { zoomControl: true }).setView([safeLat, safeLng], 16);
      addOsmTile(map);

      const marker = window.L.marker([safeLat, safeLng], {
        draggable: true,
        icon: makePinIcon("#2563eb", false)
      }).addTo(map);

      const circle = window.L.circle([safeLat, safeLng], {
        radius: safeRad,
        color: "#2563eb",
        weight: 2,
        fillColor: "#3b82f6",
        fillOpacity: 0.18
      }).addTo(map);

      // دستگیرهٔ تغییر اندازه روی لبهٔ شرقی دایره — کشیدن با ماوس شعاع را عوض می‌کند
      function handleLatLng(center, meters) {
        const lat = center.lat;
        const dLng = (meters / (111320 * Math.cos(lat * Math.PI / 180)));
        return [lat, center.lng + dLng];
      }
      const handle = window.L.marker(handleLatLng({ lat: safeLat, lng: safeLng }, safeRad), {
        draggable: true,
        icon: window.L.divIcon({
          className: "",
          html: '<div style="width:16px;height:16px;border-radius:50%;background:#fff;border:3px solid #2563eb;box-shadow:0 1px 4px rgba(0,0,0,.35);cursor:ew-resize;"></div>',
          iconSize: [16, 16],
          iconAnchor: [8, 8]
        })
      }).addTo(map);

      function syncHandle() {
        const c = circle.getLatLng();
        handle.setLatLng(handleLatLng(c, circle.getRadius()));
      }

      function radiusLabel(m) {
        return m >= 1000 ? (m / 1000).toFixed(2) + " کیلومتر" : Math.round(m) + " متر";
      }

      handle.on("drag", () => {
        const c = circle.getLatLng();
        const p = handle.getLatLng();
        const dist = window.L.latLng(c.lat, c.lng).distanceTo(window.L.latLng(c.lat, p.lng));
        circle.setRadius(Math.max(5, Math.round(dist)));
        circle.setTooltipContent("شعاع: " + radiusLabel(circle.getRadius()));
      });
      handle.on("dragend", () => {
        const r = Math.max(5, Math.round(circle.getRadius()));
        circle.setRadius(r);
        syncHandle();
        if (dotNetRef) {
          dotNetRef.invokeMethodAsync("OnRadiusPicked", r).catch(() => {});
        }
      });

      circle.bindTooltip("شعاع: " + radiusLabel(safeRad), { direction: "top", sticky: true });

      function notify(newLat, newLng) {
        const rLat = Number(newLat.toFixed(6));
        const rLng = Number(newLng.toFixed(6));
        marker.setLatLng([rLat, rLng]);
        circle.setLatLng([rLat, rLng]);
        try { syncHandle(); } catch (_) {}
        if (dotNetRef) {
          dotNetRef.invokeMethodAsync("OnMapPicked", rLat, rLng).catch(() => {});
        }
      }

      map.on("click", (e) => notify(e.latlng.lat, e.latlng.lng));
      marker.on("dragend", () => {
        const p = marker.getLatLng();
        notify(p.lat, p.lng);
      });

      maps.set(elId, { map, marker, circle, handle });
      setTimeout(() => { try { map.invalidateSize(); } catch (_) {} }, 180);
      return true;
    } catch (err) {
      console.error("[hrmGeo.initPickerMap]", err);
      return false;
    }
  }

  function updatePicker(elId, lat, lng, radius) {
    const entry = maps.get(elId);
    if (!entry) return;
    const safeLat = Number(lat);
    const safeLng = Number(lng);
    const safeRad = Math.max(5, Number(radius) || 150);
    if (!isNaN(safeLat) && !isNaN(safeLng)) {
      entry.marker.setLatLng([safeLat, safeLng]);
      entry.circle.setLatLng([safeLat, safeLng]);
      entry.circle.setRadius(safeRad);
      entry.map.panTo([safeLat, safeLng], { animate: true });
    } else {
      entry.circle.setRadius(safeRad);
    }
    if (entry.handle) {
      const c = entry.circle.getLatLng();
      const dLng = safeRad / (111320 * Math.cos(c.lat * Math.PI / 180));
      entry.handle.setLatLng([c.lat, c.lng + dLng]);
    }
    if (entry.circle.getTooltip()) {
      entry.circle.setTooltipContent("شعاع: " + (safeRad >= 1000 ? (safeRad / 1000).toFixed(2) + " کیلومتر" : Math.round(safeRad) + " متر"));
    }
  }

  // ── 2.5 نمایش موقعیت فعلی روی نقشهٔ انتخاب محدوده (سنجش دقت GPS) ─────────
  function showMyPosition(elId, lat, lng, accuracy) {
    try {
      ensureLeaflet();
      const entry = maps.get(elId);
      if (!entry) return false;
      if (entry.myAccuracy) { entry.map.removeLayer(entry.myAccuracy); entry.myAccuracy = null; }
      if (entry.myMarker) { entry.map.removeLayer(entry.myMarker); entry.myMarker = null; }

      const acc = Number(accuracy) || 0;
      if (acc > 0) {
        entry.myAccuracy = window.L.circle([lat, lng], {
          radius: acc, color: "#dc2626", weight: 1.5, dashArray: "5 4",
          fillColor: "#ef4444", fillOpacity: 0.10
        }).addTo(entry.map);
      }
      entry.myMarker = window.L.marker([lat, lng], { icon: makePinIcon("#dc2626", true) })
        .addTo(entry.map)
        .bindPopup(`<b>موقعیت فعلی شما</b><br/>دقت گزارش‌شده: ~${Math.round(acc)} متر`)
        .openPopup();

      // اگر دایرهٔ دقت بزرگ‌تر از شعاع مجاز است، واضح بگویید
      const zone = entry.circle.getRadius();
      if (acc > zone) {
        window.hrmGeo.__lastWarning = `دقت GPS (${Math.round(acc)} متر) از شعاع مجاز (${Math.round(zone)} متر) بزرگ‌تر است.`;
      } else {
        window.hrmGeo.__lastWarning = null;
      }
      return true;
    } catch (err) {
      console.error("[hrmGeo.showMyPosition]", err);
      return false;
    }
  }

  // ── 3. Employee Self-Service Live Map ─────────────────────────────────────
  function initEmployeeMap(elId, zones, userLat, userLng, accuracy) {
    try {
      ensureLeaflet();
      const el = document.getElementById(elId);
      if (!el) return false;
      destroyMap(elId);

      const hasUser = typeof userLat === "number" && typeof userLng === "number" && !isNaN(userLat) && !isNaN(userLng);
      const firstZ = (zones && zones.length > 0) ? zones[0] : null;
      const center = hasUser
        ? [userLat, userLng]
        : (firstZ ? [firstZ.latitude, firstZ.longitude] : [35.7219, 51.3347]);

      const map = window.L.map(el, { zoomControl: true }).setView(center, 16);
      addOsmTile(map);

      const bounds = [];

      if (Array.isArray(zones)) {
        for (const z of zones) {
          const zc = window.L.circle([z.latitude, z.longitude], {
            radius: Math.max(5, z.radiusMeters || 150),
            color: "#059669",
            weight: 2,
            fillColor: "#10b981",
            fillOpacity: 0.16
          }).addTo(map);
          zc.bindTooltip(`${z.title} (شعاع ${z.radiusMeters} متر)`, { direction: "top" });
          window.L.marker([z.latitude, z.longitude], { icon: makePinIcon("#059669", false) })
            .addTo(map)
            .bindPopup(`<b>${z.title}</b><br/>شعاع مجاز: ${z.radiusMeters} متر`);
          bounds.push([z.latitude, z.longitude]);
        }
      }

      if (hasUser) {
        if (accuracy && accuracy > 5 && accuracy < 1500) {
          window.L.circle([userLat, userLng], {
            radius: accuracy,
            color: "#2563eb",
            weight: 1,
            dashArray: "4 4",
            fillColor: "#3b82f6",
            fillOpacity: 0.10
          }).addTo(map);
        }
        window.L.marker([userLat, userLng], { icon: makePinIcon("#2563eb", true) })
          .addTo(map)
          .bindPopup(`<b>موقعیت فعلی شما</b><br/>دقت GPS: ~${Math.round(accuracy || 0)} متر`);
        bounds.push([userLat, userLng]);
      }

      if (bounds.length > 1) {
        map.fitBounds(bounds, { padding: [36, 36], maxZoom: 17 });
      }

      maps.set(elId, { map });
      setTimeout(() => { try { map.invalidateSize(); } catch (_) {} }, 180);
      return true;
    } catch (err) {
      console.error("[hrmGeo.initEmployeeMap]", err);
      return false;
    }
  }

  // ── 4. Manager Punch Inspection Map (Popup) ───────────────────────────────
  function initInspectMap(elId, punchLat, punchLng, zoneLat, zoneLng, zoneRadius, zoneTitle) {
    try {
      ensureLeaflet();
      const el = document.getElementById(elId);
      if (!el) return false;
      destroyMap(elId);

      const hasPunch = typeof punchLat === "number" && typeof punchLng === "number" && !isNaN(punchLat) && !isNaN(punchLng);
      const hasZone = typeof zoneLat === "number" && typeof zoneLng === "number" && !isNaN(zoneLat) && !isNaN(zoneLng);
      const center = hasPunch ? [punchLat, punchLng] : (hasZone ? [zoneLat, zoneLng] : [35.7219, 51.3347]);

      const map = window.L.map(el, { zoomControl: true }).setView(center, 16);
      addOsmTile(map);

      const bounds = [];
      if (hasZone) {
        window.L.circle([zoneLat, zoneLng], {
          radius: Math.max(5, zoneRadius || 150),
          color: "#059669",
          weight: 2,
          fillColor: "#10b981",
          fillOpacity: 0.18
        }).addTo(map);
        window.L.marker([zoneLat, zoneLng], { icon: makePinIcon("#059669", false) })
          .addTo(map)
          .bindPopup(`<b>محدوده: ${zoneTitle || "مجاز"}</b><br/>شعاع ${zoneRadius || 150} متر`);
        bounds.push([zoneLat, zoneLng]);
      }
      if (hasPunch) {
        window.L.marker([punchLat, punchLng], { icon: makePinIcon("#e11d48", true) })
          .addTo(map)
          .bindPopup("<b>محل ثبت تردد کارمند</b>");
        bounds.push([punchLat, punchLng]);
      }
      if (hasZone && hasPunch) {
        window.L.polyline([[zoneLat, zoneLng], [punchLat, punchLng]], {
          color: "#e11d48", weight: 2, dashArray: "6 6"
        }).addTo(map);
        map.fitBounds(bounds, { padding: [40, 40], maxZoom: 17 });
      }

      maps.set(elId, { map });
      setTimeout(() => { try { map.invalidateSize(); } catch (_) {} }, 220);
      return true;
    } catch (err) {
      console.error("[hrmGeo.initInspectMap]", err);
      return false;
    }
  }

  // ── 5. Live Camera (Mobile Front Cam + Desktop Webcam + No-Webcam Detect) ──
  async function detectCamera() {
    const ua = navigator.userAgent || "";
    const isMobile = /Android|iPhone|iPad|iPod|Mobile/i.test(ua);
    // گوشی و تبلت همیشه دارای دوربین هستند؛ پس هرگز معاف از سلفی نمی‌شوند
    if (isMobile) {
      return { hasCamera: true, isMobile: true, count: 1, reason: "دستگاه موبایل دارای دوربین است (سلفی الزامی)" };
    }
    if (!navigator.mediaDevices || !navigator.mediaDevices.enumerateDevices) {
      return { hasCamera: false, isMobile: false, count: 0, reason: "وب‌کمی روی این سیستم شناسایی نشد" };
    }
    try {
      const devices = await navigator.mediaDevices.enumerateDevices();
      const cams = devices.filter((d) => d.kind === "videoinput");
      if (cams.length > 0) {
        return { hasCamera: true, isMobile: false, count: cams.length, reason: `${cams.length} دوربین/وب‌کم روی دستگاه شناسایی شد (سلفی الزامی)` };
      }
      return { hasCamera: false, isMobile: false, count: 0, reason: "وب‌کمی به این سیستم متصل نیست (ثبت بدون عکس مجاز است)" };
    } catch (_) {
      // در صورت خطای دسترسی، به صورت امن فرض می‌کنیم ممکن است دوربین وجود داشته باشد
      return { hasCamera: true, isMobile: false, count: 1, reason: "نیازمند بررسی دسترسی دوربین" };
    }
  }

  async function startCamera(videoId) {
    try {
      stopCamera(videoId);
      if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
        return { ok: false, noDevice: false, error: "مرورگر شما اجازهٔ دسترسی به دوربین را ندارد (روی موبایل اتصال HTTPS لازم است)." };
      }
      let stream = null;
      try {
        stream = await navigator.mediaDevices.getUserMedia({
          video: { facingMode: "user", width: { ideal: 640 }, height: { ideal: 480 } },
          audio: false
        });
      } catch (e1) {
        if (e1 && (e1.name === "NotFoundError" || e1.name === "DevicesNotFoundError")) {
          throw e1;
        }
        // Fallback برای وب‌کم‌های دسکتاپ بدون پشتیبانی از facingMode
        stream = await navigator.mediaDevices.getUserMedia({ video: true, audio: false });
      }

      const video = document.getElementById(videoId);
      if (!video) {
        stream.getTracks().forEach((t) => t.stop());
        return { ok: false, noDevice: false, error: "المان نمایش دوربین یافت نشد." };
      }
      video.srcObject = stream;
      video.setAttribute("playsinline", "true");
      video.muted = true;
      await video.play();
      streams.set(videoId, stream);
      return { ok: true, noDevice: false };
    } catch (err) {
      let msg = "دسترسی به دوربین (موبایل یا وب‌کم) برقرار نشد.";
      let noDevice = false;
      if (err && (err.name === "NotAllowedError" || err.name === "PermissionDeniedError"))
        msg = "اجازهٔ دسترسی به دوربین رد شد؛ چون دستگاه دارای دوربین است لطفاً از تنظیمات مرورگر اجازه دهید.";
      else if (err && (err.name === "NotFoundError" || err.name === "DevicesNotFoundError")) {
        noDevice = true;
        msg = "هیچ دوربین یا وب‌کمی به این سیستم متصل نیست؛ می‌توانید بدون عکس تردد ثبت کنید.";
      } else if (err && err.name === "NotReadableError")
        msg = "دوربین در برنامهٔ دیگری در حال استفاده است.";
      return { ok: false, noDevice, error: msg };
    }
  }

  function captureFrame(videoId, labelText) {
    try {
      const video = document.getElementById(videoId);
      if (!video || !video.videoWidth || !video.videoHeight) {
        return { ok: false, error: "دوربین هنوز آماده نیست؛ یک لحظه صبر کنید و دوباره عکس بگیرید." };
      }
      const maxW = 480;
      const scale = Math.min(1, maxW / video.videoWidth);
      const w = Math.round(video.videoWidth * scale);
      const h = Math.round(video.videoHeight * scale);

      const canvas = document.createElement("canvas");
      canvas.width = w;
      canvas.height = h;
      const ctx = canvas.getContext("2d");

      // تصویر آینه‌ای طبیعی برای سلفی
      ctx.save();
      ctx.translate(w, 0);
      ctx.scale(-1, 1);
      ctx.drawImage(video, 0, 0, w, h);
      ctx.restore();

      // نوار واترمارک ظریف پایین عکس (ساعت/برچسب)
      if (labelText) {
        ctx.fillStyle = "rgba(15, 23, 42, 0.62)";
        ctx.fillRect(0, h - 26, w, 26);
        ctx.fillStyle = "#f8fafc";
        ctx.font = "600 11px Vazirmatn, Tahoma, sans-serif";
        ctx.textAlign = "right";
        ctx.fillText(labelText, w - 10, h - 9);
      }

      const dataUrl = canvas.toDataURL("image/jpeg", 0.74);
      return { ok: true, dataUrl };
    } catch (err) {
      return { ok: false, error: "خطا در ثبت تصویر از دوربین." };
    }
  }

  function stopCamera(videoId) {
    const st = streams.get(videoId);
    if (st) {
      st.getTracks().forEach((t) => { try { t.stop(); } catch (_) {} });
      streams.delete(videoId);
    }
    const video = document.getElementById(videoId);
    if (video) {
      try { video.srcObject = null; } catch (_) {}
    }
  }

  function getDeviceInfo() {
    const ua = navigator.userAgent || "";
    const isMobile = /Android|iPhone|iPad|iPod|Mobile/i.test(ua);
    let os = "دسکتاپ";
    if (/Android/i.test(ua)) os = "موبایل اندروید";
    else if (/iPhone|iPad|iPod/i.test(ua)) os = "موبایل iOS";
    else if (/Windows/i.test(ua)) os = "دسکتاپ ویندوز";
    else if (/Mac/i.test(ua)) os = "دسکتاپ مک";
    else if (/Linux/i.test(ua)) os = "دسکتاپ لینوکس";

    let browser = "مرورگر";
    if (/Edg\//i.test(ua)) browser = "Edge";
    else if (/Chrome\//i.test(ua)) browser = "Chrome";
    else if (/Safari\//i.test(ua)) browser = "Safari";
    else if (/Firefox\//i.test(ua)) browser = "Firefox";

    return { isMobile, label: `${os} · ${browser}` };
  }

  // Injection of small pulse animation keyframe once
  if (!document.getElementById("hrm-geo-pulse-style")) {
    const st = document.createElement("style");
    st.id = "hrm-geo-pulse-style";
    st.textContent = "@keyframes hrmPulse{0%{transform:scale(.9);opacity:.5}70%{transform:scale(2.1);opacity:0}100%{transform:scale(.9);opacity:0}} .hrm-leaflet-pin{background:transparent!important;border:none!important;}";
    document.head.appendChild(st);
  }

  window.hrmGeo = {
    getCurrentPosition,
    initPickerMap,
    updatePicker,
    showMyPosition,
    initEmployeeMap,
    initInspectMap,
    destroyMap
  };

  window.hrmCam = {
    detect: detectCamera,
    start: startCamera,
    capture: captureFrame,
    stop: stopCamera,
    getDeviceInfo
  };
})();
