(function () {
  var en = document.getElementById("langEn");
  var fa = document.getElementById("langFa");

  function apply(lang) {
    var isFa = lang === "fa";
    document.documentElement.lang = isFa ? "fa" : "en";
    document.documentElement.dir = isFa ? "rtl" : "ltr";
    document.querySelectorAll("[data-lang]").forEach(function (el) {
      el.hidden = el.getAttribute("data-lang") !== lang;
    });
    if (en) en.setAttribute("aria-pressed", String(!isFa));
    if (fa) fa.setAttribute("aria-pressed", String(isFa));
    try { localStorage.setItem("typefixer-lang", lang); } catch (e) { /* storage may be disabled */ }
  }

  if (en && fa) {
    en.addEventListener("click", function () { apply("en"); });
    fa.addEventListener("click", function () { apply("fa"); });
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
  }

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

  var tabs = Array.prototype.slice.call(document.querySelectorAll(".gallery-tab"));
  var image = document.getElementById("galleryImage");
  var captionEn = document.getElementById("galleryCaption");
  var captionFa = document.getElementById("galleryCaptionFa");
  if (tabs.length && image) {
    tabs.forEach(function (tab) {
      tab.addEventListener("click", function () {
        tabs.forEach(function (item) {
          item.classList.remove("active");
          item.setAttribute("aria-selected", "false");
        });
        tab.classList.add("active");
        tab.setAttribute("aria-selected", "true");
        image.src = tab.getAttribute("data-src");
        image.alt = tab.getAttribute("data-alt") || "";
        if (captionEn) captionEn.textContent = tab.getAttribute("data-en") || "";
        if (captionFa) captionFa.textContent = tab.getAttribute("data-fa") || "";
      });
    });
  }
})();
