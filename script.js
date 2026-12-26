/* Full Art Spire — showcase interactions (vanilla JS, zero dependencies) */

(() => {
  const reducedMotionQuery = window.matchMedia("(prefers-reduced-motion: reduce)");
  let animationsPaused = false;
  const reduced = () => reducedMotionQuery.matches;
  const motionStopped = () => reduced() || animationsPaused;

  function syncUrlParam(key, value, defaultValue) {
    try {
      const url = new URL(window.location.href);
      if (!value || value === defaultValue) url.searchParams.delete(key);
      else url.searchParams.set(key, value);
      window.history.replaceState(null, "", url.pathname + url.search + url.hash);
    } catch {
      /* ignore history restrictions on file:// or sandboxed frames */
    }
  }

  function readUrlParam(key) {
    try {
      return new URLSearchParams(window.location.search).get(key);
    } catch {
      return null;
    }
  }

  // 1. Light / dark theme toggle (graceful fallback when storage is blocked)
  function initThemeToggle() {
    const btn = document.querySelector("[data-theme-toggle]");
    if (!btn) return;
    const root = document.documentElement;
    const systemDark = window.matchMedia("(prefers-color-scheme: dark)");
    const themeMetas = Array.from(document.querySelectorAll('meta[name="theme-color"]'));
    const current = () => root.getAttribute("data-theme") || (systemDark.matches ? "dark" : "light");

    function syncThemeMeta(theme) {
      const color = theme === "dark" ? "#141210" : "#f9f5ee";
      for (const meta of themeMetas) meta.setAttribute("content", color);
    }

    const updateLabel = () => {
      const theme = current();
      btn.setAttribute("aria-label", theme === "dark" ? "Switch to light theme" : "Switch to dark theme");
      if (root.hasAttribute("data-theme")) syncThemeMeta(theme);
    };

    updateLabel();
    systemDark.addEventListener("change", updateLabel);
    btn.addEventListener("click", () => {
      const next = current() === "dark" ? "light" : "dark";
      root.setAttribute("data-theme", next);
      try { localStorage.setItem("fas-theme", next); } catch { /* storage blocked */ }
      syncThemeMeta(next);
      updateLabel();
    });
  }

  // 2. Accessible before / after sliders driven by native <input type="range">
  function initBeforeAfter() {
    for (const viewport of document.querySelectorAll("[data-ba]")) {
      const range = viewport.querySelector(".ba-range");
      if (!range) continue;
      const update = () => {
        const val = Math.min(100, Math.max(0, Number(range.value) || 0));
        viewport.style.setProperty("--pos", `${val}%`);
        range.setAttribute("aria-valuetext", `${val}% full art`);
      };
      range.addEventListener("input", update);
      range.addEventListener("change", update);
      update();
    }
  }

  // 3. Browser parallax approximation from the shipped background + foreground layers (pointer + keyboard)
  function initDepthParallax() {
    const stages = document.querySelectorAll("[data-depth-stage]");
    const hints = document.querySelectorAll("[data-depth-hint]");

    function syncHintText() {
      for (const hint of hints) {
        hint.textContent = reduced()
          ? "Static view shown because Reduced Motion is enabled."
          : "Move your pointer over a card, drag across it, or focus a card and use arrow keys.";
      }
    }
    syncHintText();
    reducedMotionQuery.addEventListener("change", syncHintText);

    for (const stage of stages) {
      let draggingTouch = false;
      let kx = 0;
      let ky = 0;

      const applyOffset = (nx, ny, active) => {
        stage.style.setProperty("--px", nx.toFixed(4));
        stage.style.setProperty("--py", ny.toFixed(4));
        stage.style.setProperty("--active", active ? "1" : "0");
      };

      const setFromClient = (clientX, clientY) => {
        if (reduced()) return;
        const rect = stage.getBoundingClientRect();
        if (!rect.width || !rect.height) return;
        const nx = Math.max(-1, Math.min(1, ((clientX - rect.left) / rect.width) * 2 - 1));
        const ny = Math.max(-1, Math.min(1, ((clientY - rect.top) / rect.height) * 2 - 1));
        kx = nx;
        ky = ny;
        applyOffset(nx, ny, true);
      };

      const reset = () => {
        draggingTouch = false;
        kx = 0;
        ky = 0;
        stage.classList.remove("is-interacting");
        applyOffset(0, 0, false);
      };

      stage.addEventListener("pointerenter", (e) => {
        if (e.pointerType === "mouse" && !reduced()) {
          stage.classList.add("is-interacting");
          setFromClient(e.clientX, e.clientY);
        }
      });
      stage.addEventListener("pointermove", (e) => {
        if (reduced()) return;
        if (e.pointerType === "mouse" || draggingTouch) {
          stage.classList.add("is-interacting");
          setFromClient(e.clientX, e.clientY);
        }
      });
      stage.addEventListener("pointerdown", (e) => {
        if (reduced()) return;
        if (e.pointerType !== "mouse") {
          draggingTouch = true;
          stage.classList.add("is-interacting");
          setFromClient(e.clientX, e.clientY);
        }
      });
      stage.addEventListener("pointerup", (e) => {
        if (e.pointerType !== "mouse") reset();
      });
      stage.addEventListener("pointercancel", reset);
      stage.addEventListener("pointerleave", reset);

      stage.addEventListener("keydown", (e) => {
        if (reduced()) return;
        const step = 0.25;
        if (e.key === "ArrowLeft") { e.preventDefault(); kx = Math.max(-1, kx - step); applyOffset(kx, ky, true); }
        else if (e.key === "ArrowRight") { e.preventDefault(); kx = Math.min(1, kx + step); applyOffset(kx, ky, true); }
        else if (e.key === "ArrowUp") { e.preventDefault(); ky = Math.max(-1, ky - step); applyOffset(kx, ky, true); }
        else if (e.key === "ArrowDown") { e.preventDefault(); ky = Math.min(1, ky + step); applyOffset(kx, ky, true); }
        else if (e.key === "Escape" || e.key === "0") { e.preventDefault(); reset(); }
      });
      stage.addEventListener("blur", reset);
    }
  }

  // 4. Shader-rendered animated WebP loops + WCAG 2.2.2 Pause/Play control
  const animToggleBtns = Array.from(document.querySelectorAll("[data-anim-toggle]"));
  const heroLoopImg = document.querySelector("img[data-hero-loop]");
  const finishLoopImgs = Array.from(document.querySelectorAll("img[data-anim-src]:not([data-hero-loop])"));

  function syncAnimatedImages() {
    const paused = motionStopped();
    if (heroLoopImg) {
      const target = paused ? heroLoopImg.dataset.stillSrc : heroLoopImg.dataset.animSrc;
      if (target && heroLoopImg.getAttribute("src") !== target) heroLoopImg.setAttribute("src", target);
    }
    for (const img of finishLoopImgs) {
      if (paused) {
        if (img.dataset.stillSrc) img.setAttribute("src", img.dataset.stillSrc);
      } else if (img.dataset.activated === "true" && img.dataset.animSrc) {
        img.setAttribute("src", img.dataset.animSrc);
      }
    }
    for (const btn of animToggleBtns) {
      btn.setAttribute("aria-pressed", animationsPaused ? "true" : "false");
      btn.textContent = animationsPaused ? "Play animations" : "Pause animations";
    }
  }

  function activateFinishLoopsIn(container) {
    const imgs = container ? Array.from(container.querySelectorAll("img[data-anim-src]")) : finishLoopImgs;
    for (const img of imgs) {
      img.dataset.activated = "true";
      if (!motionStopped() && img.dataset.animSrc) img.setAttribute("src", img.dataset.animSrc);
    }
  }

  function initAnimatedLoops() {
    for (const btn of animToggleBtns) {
      btn.addEventListener("click", () => {
        animationsPaused = !animationsPaused;
        syncAnimatedImages();
      });
    }
    reducedMotionQuery.addEventListener("change", syncAnimatedImages);
    syncAnimatedImages();

    if ("IntersectionObserver" in window && finishLoopImgs.length) {
      const io = new IntersectionObserver((entries) => {
        for (const entry of entries) {
          if (entry.isIntersecting) {
            activateFinishLoopsIn(entry.target.parentElement);
            io.unobserve(entry.target);
          }
        }
      }, { rootMargin: "160px 0px" });
      for (const img of finishLoopImgs) io.observe(img);
    }
  }

  // 5. Generic ARIA tablist wiring with URL query sync
  function initTablist(selector, { param, attr, defaultValue, onActivate } = {}) {
    const tablist = document.querySelector(selector);
    if (!tablist) return;
    const tabs = Array.from(tablist.querySelectorAll('[role="tab"]'));
    if (!tabs.length) return;

    function activate(tab, { moveFocus = false, updateUrl = true } = {}) {
      for (const candidate of tabs) {
        const selected = candidate === tab;
        candidate.setAttribute("aria-selected", selected ? "true" : "false");
        candidate.tabIndex = selected ? 0 : -1;
        const panelId = candidate.getAttribute("aria-controls");
        const panel = panelId ? document.getElementById(panelId) : null;
        if (!panel) continue;
        panel.hidden = !selected;
        if (selected && onActivate) onActivate(panel, candidate);
      }
      if (updateUrl && param) {
        syncUrlParam(param, tab.dataset[attr], defaultValue);
      }
      if (moveFocus) tab.focus();
    }

    for (const tab of tabs) {
      tab.addEventListener("click", () => activate(tab));
      tab.addEventListener("keydown", (e) => {
        const idx = tabs.indexOf(tab);
        let next = -1;
        if (e.key === "ArrowRight") next = (idx + 1) % tabs.length;
        else if (e.key === "ArrowLeft") next = (idx - 1 + tabs.length) % tabs.length;
        else if (e.key === "Home") next = 0;
        else if (e.key === "End") next = tabs.length - 1;
        if (next >= 0) {
          e.preventDefault();
          activate(tabs[next], { moveFocus: true });
        }
      });
    }

    const initialVal = param ? readUrlParam(param) : null;
    if (initialVal) {
      const match = tabs.find((t) => t.dataset[attr] === initialVal);
      if (match) activate(match, { moveFocus: false, updateUrl: false });
    }
  }

  // 6. Clean Art (V) interactive toggle & hold-V demonstration
  function initCleanArt() {
    const toggle = document.querySelector("[data-clean-art-toggle]");
    const stage = document.querySelector("[data-clean-art-stage]");
    if (!toggle || !stage) return;
    const framed = stage.querySelector(".clean-art-framed");
    const overlay = stage.querySelector(".clean-art-overlay");

    let lockedOn = false;
    let holdingV = false;

    function render() {
      const clean = lockedOn || holdingV;
      stage.classList.toggle("is-clean", clean);
      toggle.setAttribute("aria-pressed", clean ? "true" : "false");
      if (framed) framed.setAttribute("aria-hidden", clean ? "true" : "false");
      if (overlay) overlay.setAttribute("aria-hidden", clean ? "false" : "true");
    }

    render();

    toggle.addEventListener("click", () => {
      lockedOn = !lockedOn;
      render();
    });

    toggle.addEventListener("keydown", (e) => {
      if ((e.key === "v" || e.key === "V") && !e.repeat && !e.ctrlKey && !e.metaKey && !e.altKey) {
        holdingV = true;
        render();
      }
    });
    toggle.addEventListener("keyup", (e) => {
      if (e.key === "v" || e.key === "V") {
        holdingV = false;
        render();
      }
    });
    toggle.addEventListener("blur", () => {
      if (holdingV) {
        holdingV = false;
        render();
      }
    });
  }

  // 7. Accessible card lightbox (<dialog>) enhancing native <a href="...full.webp"> links
  function initLightbox() {
    const dialog = document.getElementById("card-lightbox");
    if (!dialog) return;
    const imgEl = dialog.querySelector("#lightbox-img");
    const titleEl = dialog.querySelector("#lightbox-title");
    const subEl = dialog.querySelector("#lightbox-sub");
    const counterEl = dialog.querySelector("#lightbox-counter");
    const liveEl = dialog.querySelector("#lightbox-live");
    const closeBtn = dialog.querySelector("#lightbox-close");
    const prevBtn = dialog.querySelector("#lightbox-prev");
    const nextBtn = dialog.querySelector("#lightbox-next");

    let group = [];
    let index = 0;
    let lastTrigger = null;

    function render() {
      const trigger = group[index];
      if (!trigger) return;
      const name = trigger.dataset.name || "";
      const poolLabel = trigger.dataset.poolLabel || "";
      const rarity = trigger.dataset.rarity || "";
      const meta = poolLabel && rarity && poolLabel !== rarity
        ? `${poolLabel}, ${rarity}`
        : (poolLabel || rarity);
      const thumbAlt = trigger.querySelector("img")?.alt;
      const fullUrl = trigger.getAttribute("href") || trigger.dataset.full || "";
      dialog.classList.toggle("is-wide", trigger.dataset.wide === "true");
      titleEl.textContent = name;
      subEl.textContent = meta;
      imgEl.src = fullUrl;
      imgEl.alt = thumbAlt || `${name} (${meta}) full-art card`;
      counterEl.textContent = `${index + 1} of ${group.length}`;
      if (liveEl) liveEl.textContent = `${name}, ${index + 1} of ${group.length}`;
      prevBtn.disabled = group.length <= 1;
      nextBtn.disabled = group.length <= 1;
    }

    function openFrom(trigger) {
      const scope = trigger.closest("[data-lightbox-group]") || document;
      group = Array.from(scope.querySelectorAll("[data-lightbox-item]"));
      index = Math.max(0, group.indexOf(trigger));
      lastTrigger = trigger;
      render();
      if (typeof dialog.showModal === "function") dialog.showModal();
      else dialog.setAttribute("open", "");
      closeBtn.focus();
    }

    function step(delta) {
      if (group.length <= 1) return;
      index = (index + delta + group.length) % group.length;
      render();
    }

    function close() {
      if (typeof dialog.close === "function" && dialog.open) dialog.close();
      else dialog.removeAttribute("open");
    }

    document.addEventListener("click", (e) => {
      if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
      const trigger = e.target.closest("[data-lightbox-item]");
      if (trigger) {
        e.preventDefault();
        openFrom(trigger);
      }
    });
    closeBtn.addEventListener("click", close);
    prevBtn.addEventListener("click", () => step(-1));
    nextBtn.addEventListener("click", () => step(1));
    dialog.addEventListener("click", (e) => { if (e.target === dialog) close(); });
    dialog.addEventListener("keydown", (e) => {
      if (e.key === "ArrowLeft") { e.preventDefault(); step(-1); }
      else if (e.key === "ArrowRight") { e.preventDefault(); step(1); }
    });
    dialog.addEventListener("close", () => {
      if (lastTrigger && typeof lastTrigger.focus === "function") lastTrigger.focus();
    });
  }

  // 8. Play silent in-game capture when scrolled into view (off under Reduced Motion; respects user pause)
  function initInGameVideo() {
    const videos = Array.from(document.querySelectorAll("video[data-ingame-video]"));
    if (!videos.length) return;
    for (const video of videos) {
      let userPaused = false;
      let programmaticPause = false;
      video.addEventListener("pause", () => {
        if (programmaticPause) { programmaticPause = false; return; }
        userPaused = true;
      });
      video.addEventListener("play", () => { userPaused = false; });
      if ("IntersectionObserver" in window) {
        const io = new IntersectionObserver((entries) => {
          for (const entry of entries) {
            if (entry.isIntersecting) {
              if (!reduced() && !userPaused && video.paused) {
                video.play().catch(() => {});
              }
            } else if (!video.paused) {
              programmaticPause = true;
              video.pause();
            }
          }
        }, { threshold: 0.35 });
        io.observe(video);
      }
      reducedMotionQuery.addEventListener("change", () => {
        if (reduced() && !video.paused) {
          programmaticPause = true;
          video.pause();
        }
      });
    }
  }

  initThemeToggle();
  initBeforeAfter();
  initDepthParallax();
  initAnimatedLoops();
  initTablist("[data-examine-tabs]", {
    param: "examine",
    attr: "view",
    defaultValue: "compare",
    onActivate: (panel) => {
      if (panel.id === "examine-panel-finishes") activateFinishLoopsIn(panel);
    },
  });
  initTablist("[data-gallery-tabs]", {
    param: "pool",
    attr: "pool",
    defaultValue: "ironclad",
  });
  initCleanArt();
  initLightbox();
  initInGameVideo();
})();
