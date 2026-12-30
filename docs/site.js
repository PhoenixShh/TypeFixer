(function () {
  var en = document.getElementById("langEn");
  var fa = document.getElementById("langFa");
  if (!en || !fa) return;

  function apply(lang) {
    var isFa = lang === "fa";
    document.documentElement.lang = isFa ? "fa" : "en";
    document.documentElement.dir = isFa ? "rtl" : "ltr";
    document.querySelectorAll("[data-lang]").forEach(function (el) {
      el.hidden = el.getAttribute("data-lang") !== lang;
    });
    en.setAttribute("aria-pressed", String(!isFa));
    fa.setAttribute("aria-pressed", String(isFa));
    try { localStorage.setItem("typefixer-lang", lang); } catch (e) { /* storage may be disabled */ }
  }

  var initial = "en";
  try {
    var saved = localStorage.getItem("typefixer-lang");
    if (saved === "fa" || saved === "en") initial = saved;
    else if ((navigator.language || "").toLowerCase().indexOf("fa") === 0) initial = "fa";
  } catch (e) { /* ignore */ }

  en.addEventListener("click", function () { apply("en"); });
  fa.addEventListener("click", function () { apply("fa"); });
  apply(initial);
})();
