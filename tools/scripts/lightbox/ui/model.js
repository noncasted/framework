"use strict";

function initialView() {
  return { k: 1, cx: 0.5, cy: 0.5, yaw: 0.52, pitch: 0.3 };
}

class ModelView {
  constructor(port, src) {
    this.port = port;
    this.canvas = document.createElement("canvas");
    port.element.prepend(this.canvas);
    port.badge.textContent = "Загрузка 3D…";
    ModelRenderer.load(src).then((model) => {
      if (!this.canvas.isConnected) { model.dispose(); return; }
      this.model = model;
      this.layout();
    }).catch((error) => {
      console.error(error);
      if (this.canvas.isConnected) port.badge.textContent = "Ошибка 3D: " + error.message;
    });
  }

  layout() {
    if (!this.model || this.frame) return;
    this.frame = requestAnimationFrame(() => {
      this.frame = null;
      const { element, view, badge } = this.port;
      const w = element.clientWidth, h = element.clientHeight;
      if (!w || !h) return;
      this.model.draw(this.canvas, view, Math.round(w * devicePixelRatio), Math.round(h * devicePixelRatio));
      badge.textContent = "3D  ·  " + formatPercent(view.k * 100);
    });
  }

  stop() {
    cancelAnimationFrame(this.frame);
    this.canvas.remove();
    this.model?.dispose();
    this.port.badge.textContent = "";
  }
}

async function modelThumbnail(media, img) {
  const model = await ModelRenderer.load(media.src);
  try {
    const canvas = document.createElement("canvas");
    model.draw(canvas, initialView(), 112, 112);
    img.src = canvas.toDataURL();
  } finally {
    model.dispose();
  }
}
