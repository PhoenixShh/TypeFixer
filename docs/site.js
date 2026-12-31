(function () {
  var en = document.getElementById("langEn");
  var fa = document.getElementById("langFa");
  var heroImage = document.getElementById("heroImage");
  var tabs = Array.prototype.slice.call(document.querySelectorAll(".gallery-tab"));
  var galleryImage = document.getElementById("galleryImage");
  var captionEn = document.getElementById("galleryCaption");
  var captionFa = document.getElementById("galleryCaptionFa");
  var currentLang = "en";
  var ASSETS = {
    hero: {
      en: "site/hero-paper-en.png",
      fa: "site/hero-paper-fa.png"
    },
    gallery: {
      en: {
        main: "site/en/main.png",
        ocr: "site/en/ocr.png",
        ai: "site/en/ai.png",
        cloud: "site/en/cloud.png",
        settings: "site/en/settings.png",
        batch: "site/en/batch.png"
      },
      fa: {
        main: "site/fa/main.png",
        ocr: "site/fa/ocr.png",
        ai: "site/fa/ai.png",
        cloud: "site/fa/cloud.png",
        settings: "site/fa/settings.png",
        batch: "site/fa/batch.png"
      }
    }
  };

  function renderHero() {
    if (!heroImage) return;
    heroImage.src = ASSETS.hero[currentLang] || ASSETS.hero.en;
    var alt = heroImage.getAttribute("data-alt-" + currentLang) || heroImage.getAttribute("data-alt-en");
    if (alt) heroImage.alt = alt;
  }

  function renderGallery() {
    if (!tabs.length || !galleryImage) return;
    var active = tabs.find(function (item) { return item.classList.contains("active"); }) || tabs[0];
    var view = active.getAttribute("data-view") || "main";
    var langAssets = ASSETS.gallery[currentLang] || ASSETS.gallery.en;
    galleryImage.src = langAssets[view] || langAssets.main;
    galleryImage.alt = active.getAttribute("data-alt-" + currentLang) || active.getAttribute("data-alt-en") || "";
    if (captionEn) captionEn.textContent = active.getAttribute("data-en") || "";
    if (captionFa) captionFa.textContent = active.getAttribute("data-fa") || "";
  }

  function apply(lang) {
    currentLang = lang === "fa" ? "fa" : "en";
    var isFa = currentLang === "fa";
    document.documentElement.lang = isFa ? "fa" : "en";
    document.documentElement.dir = isFa ? "rtl" : "ltr";
    document.querySelectorAll("[data-lang]").forEach(function (el) {
      el.hidden = el.getAttribute("data-lang") !== currentLang;
    });
    if (en) en.setAttribute("aria-pressed", String(!isFa));
    if (fa) fa.setAttribute("aria-pressed", String(isFa));
    renderHero();
    renderGallery();
    try { localStorage.setItem("typefixer-lang", currentLang); } catch (e) { /* storage may be disabled */ }
  }

  if (en && fa) {
    en.addEventListener("click", function () { apply("en"); });
    fa.addEventListener("click", function () { apply("fa"); });
  }

  tabs.forEach(function (tab) {
    tab.addEventListener("click", function () {
      tabs.forEach(function (item) {
        item.classList.remove("active");
        item.setAttribute("aria-selected", "false");
      });
      tab.classList.add("active");
      tab.setAttribute("aria-selected", "true");
      renderGallery();
    });
  });

  var initial = "en";
  try {
    var param = new URLSearchParams(window.location.search).get("lang");
    var saved = localStorage.getItem("typefixer-lang");
    if (param === "fa" || param === "en") initial = param;
    else if (saved === "fa" || saved === "en") initial = saved;
    else if ((navigator.language || "").toLowerCase().indexOf("fa") === 0) initial = "fa";
  } catch (e) {
    try {
      var fallback = new URLSearchParams(window.location.search).get("lang");
      if (fallback === "fa" || fallback === "en") initial = fallback;
    } catch (ignored) { /* ignore */ }
  }
  apply(initial);

  var toggle = document.getElementById("navToggle");
  var nav = document.getElementById("primaryNav");
  if (toggle && nav) {
    toggle.addEventListener("click", function () {
      var open = nav.classList.toggle("open");
      toggle.setAttribute("aria-expanded", String(open));
    });
    nav.addEventListener("click", function (event) {
      if (event.target && event.target.tagName === "A") {
        nav.classList.remove("open");
        toggle.setAttribute("aria-expanded", "false");
      }
    });
    document.addEventListener("keydown", function (event) {
      if (event.key === "Escape") {
        nav.classList.remove("open");
        toggle.setAttribute("aria-expanded", "false");
      }
    });
  }
})();
