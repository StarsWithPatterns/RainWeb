// On-screen buttons for phones and tablets. They stand for actions in the game, so changed keys make no difference.
// A code is "T:action,direction", with the game's own numbers for actions.
const LEFT = 'T:1,0', RIGHT = 'T:1,1', DOWN = 'T:2,0', UP = 'T:2,1';
const BUTTONS = [['jump', 'Jump', 'T:0,1'], ['throw', 'Throw', 'T:4,1'], ['grab', 'Grab', 'T:3,1'], ['map', 'Map', 'T:11,1'], ['special', 'Special', 'T:34,1'], ['pause', 'Pause', 'T:5,1']];

// Which directions a push of the stick means. x and y go from -1 to 1, y is up. Pushing sideways counts a little
// easier than up and down, because running is what it is used for most.
export function directions(x, y) {
  const out = []; if (Math.hypot(x, y) < 0.3) return out;
  const a = Math.atan2(Math.abs(y), Math.abs(x)) * 180 / Math.PI;
  if (a < 62) out.push(x < 0 ? LEFT : RIGHT); if (a > 30) out.push(y < 0 ? DOWN : UP);
  return out;
}

export class Touch {
  // send(code, down) passes a button on to the game.
  constructor(panel, send) {
    this.send = send; this.held = new Map(); this.mode = 'auto'; this.used = matchMedia?.('(pointer: coarse)').matches ?? false; this.playing = false;
    const root = this.root = document.createElement('div'); root.className = 'touch'; root.hidden = true; root.setAttribute('aria-hidden', 'true');
    this.stick = document.createElement('div'); this.stick.className = 'touch-stick'; this.knob = document.createElement('div'); this.stick.append(this.knob); root.append(this.stick);
    this.follow(this.stick, e => this.push(e), () => this.push(null));
    for (const [id, label, code] of BUTTONS) {
      const b = document.createElement('div'); b.className = `touch-button touch-${id}`; b.textContent = label; root.append(b);
      this.follow(b, () => { b.classList.add('on'); this.hold(id, [code]); }, () => { b.classList.remove('on'); this.hold(id, []); });
    }
    root.addEventListener('contextmenu', e => e.preventDefault()); panel.append(root);
    panel.addEventListener('pointerdown', e => { if (e.pointerType === 'touch' && !this.used) { this.used = true; this.show(); } }, true);
  }
  follow(el, on, off) {
    let id = null; const end = e => { if (e.pointerId === id) { id = null; off(); } };
    el.addEventListener('pointerdown', e => { if (id !== null) return; e.preventDefault(); id = e.pointerId; try { el.setPointerCapture(id); } catch { /* the finger is already gone */ } on(e); });
    el.addEventListener('pointermove', e => { if (e.pointerId === id) on(e); });
    for (const t of ['pointerup', 'pointercancel', 'lostpointercapture']) el.addEventListener(t, end);
  }
  push(e) {
    if (!e) { this.knob.style.transform = ''; this.hold('stick', []); return; }
    const r = this.stick.getBoundingClientRect(), R = r.width / 2; let x = (e.clientX - r.left - R) / (R * 0.75), y = (r.top + R - e.clientY) / (R * 0.75); const n = Math.hypot(x, y); if (n > 1) { x /= n; y /= n; }
    this.knob.style.transform = `translate(${x * R * 0.55}px, ${-y * R * 0.55}px)`; this.hold('stick', directions(x, y));
  }
  hold(who, codes) {
    const was = this.held.get(who) ?? []; this.held.set(who, codes);
    for (const c of was) if (!codes.includes(c)) this.send(c, false);
    for (const c of codes) if (!was.includes(c)) this.send(c, true);
  }
  release() { for (const who of this.held.keys()) this.hold(who, []); for (const b of this.root.querySelectorAll('.on')) b.classList.remove('on'); this.knob.style.transform = ''; }
  // mode: auto, on or off. playing: whether slugcat is on screen, rather than a menu.
  show(mode = this.mode, playing = this.playing) {
    this.mode = mode; this.playing = playing; const yes = playing && (mode === 'on' || mode === 'auto' && this.used);
    if (!yes && !this.root.hidden) this.release(); this.root.hidden = !yes; this.root.parentElement.classList.toggle('touching', mode === 'on' || mode === 'auto' && this.used);
  }
}

// A finger has no pointer to aim with first, and the game only presses what the pointer is already on. So a tap moves
// the pointer there, waits a moment, and then presses, for as long as the finger stays down.
export function taps(post, wait = 90) {
  let at = null, down = false, pressed = false, timer = 0;
  const press = () => { pressed = true; post({ ...at, buttons: 1 }); if (!down) timer = setTimeout(lift, wait); }, lift = () => { pressed = false; post({ ...at, buttons: 0 }); };
  return (type, x, y) => {
    at = { x, y };
    if (type === 'pointerdown') { clearTimeout(timer); down = true; pressed = false; post({ ...at, buttons: 0 }); timer = setTimeout(press, wait); }
    else if (type === 'pointermove') { if (down) post({ ...at, buttons: pressed ? 1 : 0 }); }
    else { down = false; if (pressed) lift(); }
  };
}
