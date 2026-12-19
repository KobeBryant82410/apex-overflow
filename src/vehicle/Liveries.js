import * as THREE from 'three';

/** 可选涂装 ID。 */
export const LIVERY_IDS = ['track-red', 'lemans-blue', 'desert-camo', 'carbon-black'];

export const LIVERY_NAMES = {
  'track-red': '赛道红 TRACK RED',
  'lemans-blue': '勒芒蓝白 LE MANS',
  'desert-camo': '沙漠迷彩 DESERT',
  'carbon-black': '碳纤黑 CARBON',
};

function canvas(size = 1024) {
  const c = document.createElement('canvas');
  c.width = c.height = size;
  return [c, c.getContext('2d')];
}

function toTexture(c, repeat = 1) {
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.repeat.set(repeat, repeat);
  t.anisotropy = 8;
  t.colorSpace = THREE.SRGBColorSpace;
  return t;
}

function roundedRect(ctx, x, y, w, h, r) {
  ctx.beginPath();
  ctx.moveTo(x + r, y);
  ctx.arcTo(x + w, y, x + w, y + h, r);
  ctx.arcTo(x + w, y + h, x, y + h, r);
  ctx.arcTo(x, y + h, x, y, r);
  ctx.arcTo(x, y, x + w, y, r);
  ctx.closePath();
}

/** 车号圆贴 + 赞助商字，让每套涂装都有可辨识的个性化信息。 */
function decals(ctx, number, accent, ink) {
  // 车门号码圆贴（UV 0..1 每个面板独立，故居中绘制）
  ctx.save();
  ctx.translate(512, 520);
  ctx.fillStyle = 'rgba(250,250,248,0.96)';
  ctx.beginPath(); ctx.arc(0, 0, 172, 0, Math.PI * 2); ctx.fill();
  ctx.lineWidth = 20; ctx.strokeStyle = accent; ctx.stroke();
  ctx.fillStyle = ink;
  ctx.font = 'bold 210px Arial, sans-serif';
  ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
  ctx.fillText(number, 0, 8);
  ctx.font = 'bold 34px Arial, sans-serif';
  ctx.fillStyle = accent;
  ctx.fillText('APEX MOTORSPORT', 0, 132);
  ctx.restore();

  // 赞助商条
  ctx.fillStyle = 'rgba(12,14,18,0.78)';
  roundedRect(ctx, 246, 838, 532, 64, 12); ctx.fill();
  ctx.fillStyle = '#f2f4f6';
  ctx.font = 'bold 40px Arial, sans-serif';
  ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
  ctx.fillText('OVERFLOW  •  4X4  •  RS', 512, 870);

  // 引擎盖贴字
  ctx.fillStyle = accent;
  ctx.font = 'bold 46px Arial, sans-serif';
  ctx.fillText('QUATTRO', 512, 170);
}

function grain(ctx, amount = 10) {
  const img = ctx.getImageData(0, 0, ctx.canvas.width, ctx.canvas.height);
  const d = img.data;
  for (let i = 0; i < d.length; i += 4) {
    const n = (Math.random() - 0.5) * amount;
    d[i] += n; d[i + 1] += n; d[i + 2] += n;
  }
  ctx.putImageData(img, 0, 0);
}

/** 生成一套涂装的颜色贴图（sRGB）。 */
export function createLiveryTexture(id = 'track-red') {
  const [c, ctx] = canvas(1024);

  if (id === 'lemans-blue') {
    ctx.fillStyle = '#123a78'; ctx.fillRect(0, 0, 1024, 1024);
    ctx.fillStyle = '#f2f5f8';
    ctx.fillRect(300, 0, 150, 1024);
    ctx.fillRect(574, 0, 150, 1024);
    ctx.fillStyle = '#d22832';
    ctx.fillRect(462, 0, 100, 1024);
    ctx.fillStyle = 'rgba(255,255,255,0.12)';
    ctx.fillRect(0, 0, 1024, 70); ctx.fillRect(0, 954, 1024, 70);
    decals(ctx, '07', '#f2f5f8', '#123a78');
    grain(ctx, 7);
  } else if (id === 'desert-camo') {
    ctx.fillStyle = '#c9a757'; ctx.fillRect(0, 0, 1024, 1024);
    const cols = ['#8a6d33', '#5d5a3a', '#ddc583'];
    for (let i = 0; i < 42; i++) {
      ctx.fillStyle = cols[i % cols.length];
      const x = Math.random() * 1024, y = Math.random() * 1024;
      const r = 46 + Math.random() * 118;
      ctx.beginPath();
      for (let k = 0; k < 7; k++) {
        const a = k / 7 * Math.PI * 2;
        const rr = r * (0.7 + Math.random() * 0.5);
        const px = x + Math.cos(a) * rr, py = y + Math.sin(a) * rr;
        if (k === 0) ctx.moveTo(px, py); else ctx.lineTo(px, py);
      }
      ctx.closePath(); ctx.fill();
    }
    ctx.strokeStyle = 'rgba(30,28,20,0.5)'; ctx.lineWidth = 8;
    for (let i = 0; i < 7; i++) {
      ctx.beginPath(); ctx.moveTo(i * 160, 0); ctx.lineTo(i * 160 - 90, 1024); ctx.stroke();
    }
    decals(ctx, '17', '#e6d4a0', '#3b3118');
    grain(ctx, 16);
  } else if (id === 'carbon-black') {
    ctx.fillStyle = '#14171b'; ctx.fillRect(0, 0, 1024, 1024);
    const cell = 12;
    for (let y = 0; y < 1024; y += cell) {
      for (let x = 0; x < 1024; x += cell) {
        const on = (Math.floor(x / cell) + Math.floor(y / cell)) % 2 === 0;
        ctx.fillStyle = on ? 'rgba(255,255,255,0.075)' : 'rgba(255,255,255,0.028)';
        ctx.fillRect(x, y, cell, cell);
      }
    }
    ctx.fillStyle = '#a6242c';
    ctx.fillRect(0, 462, 1024, 100);
    ctx.fillStyle = 'rgba(200,30,40,0.55)';
    ctx.fillRect(0, 440, 1024, 12); ctx.fillRect(0, 572, 1024, 12);
    decals(ctx, '07', '#d2323a', '#e8eaec');
    grain(ctx, 8);
  } else {
    // 赛道红（默认）：深红底 + 双白条纹 + 细金线
    ctx.fillStyle = '#7a1620'; ctx.fillRect(0, 0, 1024, 1024);
    const grad = ctx.createLinearGradient(0, 0, 0, 1024);
    grad.addColorStop(0, 'rgba(255,255,255,0.10)');
    grad.addColorStop(0.5, 'rgba(255,255,255,0)');
    grad.addColorStop(1, 'rgba(0,0,0,0.22)');
    ctx.fillStyle = grad; ctx.fillRect(0, 0, 1024, 1024);
    ctx.fillStyle = 'rgba(246,246,242,0.92)';
    ctx.fillRect(352, 0, 46, 1024);
    ctx.fillRect(626, 0, 46, 1024);
    ctx.fillStyle = '#c9a24a';
    ctx.fillRect(400, 0, 9, 1024);
    ctx.fillRect(615, 0, 9, 1024);
    decals(ctx, '07', '#c9a24a', '#5c1018');
    grain(ctx, 9);
  }

  return toTexture(c);
}

/**
 * 给 createCarModel 的返回值切换涂装。
 * carModel.group.userData.paintMaterial 由 CarModel.js 暴露。
 */
export function applyLivery(carModel, id = 'track-red') {
  const group = carModel?.group;
  const m = group?.userData?.paintMaterial;
  if (!m) return null;
  const key = LIVERY_IDS.includes(id) ? id : 'track-red';
  if (m.map && m.map.userData?.livery !== key) m.map.dispose();
  const tex = createLiveryTexture(key);
  tex.userData.livery = key;
  m.map = tex;
  m.color.setHex(0xffffff);
  m.needsUpdate = true;
  group.userData.livery = key;
  return tex;
}
