(function () {
  var en = document.getElementById("langEn");
  var fa = document.getElementById("langFa");
  var heroImage = document.getElementById("heroImage");
  var tabs = Array.prototype.slice.call(document.querySelectorAll(".gallery-tab"));
  var galleryImage = document.getElementById("galleryImage");
  var captionEn = document.getElementById("galleryCaption");
  var captionFa = document.getElementById("galleryCaptionFa");
  var currentLang = "en";

  function renderHero() {
    if (!heroImage) return;
    var src = heroImage.getAttribute("data-src-" + currentLang);
    var alt = heroImage.getAttribute("data-alt-" + currentLang);
    if (src) heroImage.src = src;
    if (alt) heroImage.alt = alt;
  }

  function renderGallery() {
    if (!tabs.length || !galleryImage) return;
    var active = tabs.find(function (item) { return item.classList.contains("active"); }) || tabs[0];
    var src = active.getAttribute("data-src-" + currentLang) || active.getAttribute("data-src-en");
    var alt = active.getAttribute("data-alt-" + currentLang) || active.getAttribute("data-alt-en") || "";
    if (src) galleryImage.src = src;
    galleryImage.alt = alt;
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
