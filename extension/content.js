// Roda em todas as páginas, mas só observa: quando um formulário com senha é enviado, avisa o background,
// que pergunta ao app se o login é novo. Nunca lê o cofre. O aviso fica num shadow DOM fechado.
(() => {
  if (window.__lenopass) return;
  window.__lenopass = true;

  const visible = i => i.getClientRects().length > 0 && getComputedStyle(i).visibility !== 'hidden';
  const textual = i => ['text', 'email', 'tel', ''].includes(i.type);
  const scopeOf = root => (root instanceof HTMLFormElement ? root : document);
  const send = msg => { try { chrome.runtime.sendMessage(msg).catch(() => {}); } catch { /* extensão recarregada */ } };

  function capture(root) {
    const inputs = [...scopeOf(root).querySelectorAll('input')].filter(i => !i.disabled && visible(i));
    const passwords = inputs.filter(i => i.type === 'password' && i.value);
    if (passwords.length) {
      const first = passwords[0];
      const user = inputs.slice(0, inputs.indexOf(first)).filter(i => textual(i) && i.value.trim()).at(-1);
      // Troca de senha (atual + nova [+ confirmação]): guarda a nova
      const password = passwords.length > 1 ? passwords[1].value : first.value;
      send({ type: 'captured', url: location.href, username: user?.value.trim() ?? '', password });
      return;
    }
    // Etapa 1 de um login em duas etapas: guarda só o usuário para a etapa da senha
    const hint = i => `${i.name} ${i.id} ${i.autocomplete} ${i.type}`;
    const user = inputs.find(i => textual(i) && i.value.trim() && /user|email|login|cpf|account|conta|usu|identifier/i.test(hint(i)));
    if (user) send({ type: 'username', username: user.value.trim() });
  }

  document.addEventListener('submit', e => { if (e.isTrusted) capture(e.target); }, true);
  document.addEventListener('click', e => {
    if (!e.isTrusted) return;
    const button = e.target.closest?.('button, input[type=submit], input[type=button], [role=button]');
    if (button) capture(button.form ?? button.closest('form') ?? document);
  }, true);
  document.addEventListener('keydown', e => {
    if (e.isTrusted && e.key === 'Enter' && e.target instanceof HTMLInputElement) capture(e.target.form ?? document);
  }, true);

  // Ainda tem um campo de senha preenchido na tela: o login não foi enviado (ou falhou e voltou)
  const loginStillOpen = () => [...document.querySelectorAll('input[type=password]')].some(visible);

  // Página nova depois do login: há algo para oferecer?
  try {
    chrome.runtime.sendMessage({ type: 'pending' }).then(p => { if (p && !loginStillOpen()) show(p); }).catch(() => {});
  } catch { /* extensão recarregada */ }

  // Mesma página (SPA): espera o formulário sumir por até 8 s
  chrome.runtime.onMessage.addListener(msg => {
    if (msg?.type !== 'prompt') return;
    const started = Date.now();
    const wait = () => {
      if (!loginStillOpen()) show(msg);
      else if (Date.now() - started < 8000) setTimeout(wait, 400);
    };
    wait();
  });

  // ───────────── Sugestões no campo de login ─────────────

  const loginHint = /user|email|login|cpf|account|conta|usu|identifier/i;
  const isLoginField = i => i instanceof HTMLInputElement && !i.disabled && !i.readOnly && visible(i) && (
    i.type === 'password' ||
    (textual(i) && (scopeOf(i.form ?? document).querySelector('input[type=password]') || loginHint.test(`${i.name} ${i.id} ${i.autocomplete} ${i.type}`))));

  let suggestions = null; // { at, data } — pergunta ao app uma vez a cada 30 s
  async function getSuggestions() {
    if (suggestions && Date.now() - suggestions.at < 30000) return suggestions.data;
    const data = await chrome.runtime.sendMessage({ type: 'suggest' }).catch(() => null);
    suggestions = { at: Date.now(), data };
    return data;
  }

  let menu = null;
  document.addEventListener('focusin', e => { if (e.isTrusted && isLoginField(e.target) && !e.target.value) openMenu(e.target); }, true);
  document.addEventListener('click', e => { if (e.isTrusted && isLoginField(e.target)) openMenu(e.target); }, true);
  document.addEventListener('keydown', e => {
    if (!menu || !e.isTrusted) return;
    if (e.key === 'Escape') closeMenu();
    else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { menu.move(e.key === 'ArrowDown' ? 1 : -1); e.preventDefault(); }
    else if (e.key === 'Enter' && menu.active >= 0) { menu.pick(); e.preventDefault(); e.stopPropagation(); }
  }, true);
  document.addEventListener('input', e => {
    if (!e.isTrusted || !isLoginField(e.target)) return;
    if (menu?.input === e.target) menu.filter(e.target.value);
    else openMenu(e.target);
  }, true);
  document.addEventListener('mousedown', e => { if (menu && e.target !== menu.host && e.target !== menu.input) closeMenu(); }, true);
  window.addEventListener('resize', () => menu?.place());
  window.addEventListener('scroll', () => menu?.place(), true);

  function closeMenu() {
    menu?.host.remove();
    menu = null;
  }

  let opening = null;
  async function openMenu(input) {
    if (menu?.input === input || opening === input) return;
    closeMenu();
    opening = input;
    const data = await getSuggestions();
    opening = null;
    if (menu || !data || (!data.locked && !data.logins?.length) || document.activeElement !== input) return;

    const host = document.createElement('lenopass-menu');
    const root = host.attachShadow({ mode: 'closed' });
    root.innerHTML = `
      <style>
        :host { all: initial; }
        .menu {
          position: fixed; z-index: 2147483647; box-sizing: border-box; min-width: 260px; max-height: 280px; overflow-y: auto;
          background: #1e1e1e; color: #ececf1; border: 1px solid #2e2e2e; border-radius: 12px; padding: 6px;
          box-shadow: 0 12px 32px #00000080; font: 13px/1.35 Inter, "Segoe UI", system-ui, sans-serif;
          scrollbar-width: thin; scrollbar-color: #3a3a3a transparent; animation: in .12s ease-out;
        }
        @keyframes in { from { opacity: 0; transform: translateY(-4px); } }
        .item { display: flex; gap: 10px; align-items: center; padding: 7px 8px; border-radius: 8px; cursor: pointer; }
        .item.active, .item:hover { background: #2a2a2a; }
        .avatar { width: 28px; height: 28px; border-radius: 8px; flex: none; display: grid; place-items: center; background: #a78bfa1f; color: #c4b5fd; font-weight: 600; box-sizing: border-box; }
        .avatar.icon { background: #f4f4f6; padding: 5px; }
        .avatar img { width: 100%; height: 100%; display: block; }
        .info { min-width: 0; display: flex; flex-direction: column; }
        .info b { font-weight: 500; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .info span { color: #8e8e99; font-size: 12px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .footer { display: flex; align-items: center; gap: 6px; color: #8e8e99; font-size: 11px; padding: 6px 8px 2px; border-top: 1px solid #2e2e2e; margin-top: 4px; }
        .footer img { width: 14px; height: 14px; border-radius: 4px; }
      </style>
      <div class="menu"></div>`;
    const box = root.querySelector('.menu');
    const logo = chrome.runtime.getURL('icons/32.png');
    const items = [];

    const row = (avatar, title, subtitle, onPick, searchable = true) => {
      const item = document.createElement('div');
      item.className = 'item';
      if (searchable) item.dataset.search = `${title} ${subtitle}`.toLowerCase();
      const info = document.createElement('div');
      info.className = 'info';
      const b = document.createElement('b');
      b.textContent = title;
      const span = document.createElement('span');
      span.textContent = subtitle;
      info.append(b, span);
      item.append(avatar, info);
      // mousedown: o campo não perde o foco antes do clique
      item.addEventListener('mousedown', e => { e.preventDefault(); if (e.isTrusted) onPick(); });
      box.append(item);
      items.push(onPick);
    };
    const avatarFor = login => {
      const a = document.createElement('div');
      if (login.icon) {
        a.className = 'avatar icon';
        const img = document.createElement('img');
        img.src = `data:image/png;base64,${login.icon}`;
        a.append(img);
      } else {
        a.className = 'avatar';
        a.textContent = (login.title || '?').slice(0, 1).toUpperCase();
      }
      return a;
    };

    if (data.locked) {
      const a = document.createElement('div');
      a.className = 'avatar icon';
      const img = document.createElement('img');
      img.src = logo;
      a.append(img);
      row(a, 'Cofre bloqueado', 'Abrir o LenoPass para desbloquear', () => {
        send({ type: 'show' });
        suggestions = null; // depois de desbloquear, pergunta de novo
        closeMenu();
      }, false);
    } else {
      for (const login of data.logins) {
        row(avatarFor(login), login.title, login.username || 'sem usuário', async () => {
          closeMenu();
          const cred = await chrome.runtime.sendMessage({ type: 'fillLogin', id: login.id }).catch(() => null);
          if (cred) fill(input, cred.username, cred.password);
        });
      }
    }
    const footer = document.createElement('div');
    footer.className = 'footer';
    const fimg = document.createElement('img');
    fimg.src = logo;
    footer.append(fimg, 'LenoPass');
    box.append(footer);

    const rows = [...box.querySelectorAll('.item')];
    const visibleRows = () => rows.filter(r => r.style.display !== 'none');
    menu = {
      host, input, active: -1,
      filter(text) {
        const q = text.trim().toLowerCase();
        for (const r of rows) r.style.display = !q || !r.dataset.search || r.dataset.search.includes(q) ? '' : 'none';
        this.active = -1;
        rows.forEach(r => r.classList.remove('active'));
        box.style.display = visibleRows().length ? '' : 'none'; // nada combina: esconde, mas volta se apagar
        this.place();
      },
      place() {
        const r = input.getBoundingClientRect();
        if (!r.width) return closeMenu();
        box.style.width = `${Math.max(r.width, 260)}px`;
        box.style.left = `${Math.min(r.left, innerWidth - Math.max(r.width, 260) - 8)}px`;
        const below = r.bottom + 6 + box.offsetHeight < innerHeight;
        box.style.top = `${below ? r.bottom + 6 : Math.max(8, r.top - 6 - box.offsetHeight)}px`;
      },
      move(step) {
        const shown = visibleRows();
        if (!shown.length) return;
        const current = shown.indexOf(rows[this.active]);
        this.active = rows.indexOf(shown[(current + step + shown.length) % shown.length]);
        rows.forEach((el, i) => el.classList.toggle('active', i === this.active));
      },
      pick() { items[this.active]?.(); },
    };
    document.documentElement.append(host);
    if (input.type !== 'password' && input.value) menu.filter(input.value);
    else menu.place();
  }

  // Preenche o login a partir do campo focado (usuário perto da senha, ou só o usuário na etapa 1)
  function fill(input, username, password) {
    const inputs = [...scopeOf(input.form ?? document).querySelectorAll('input')].filter(i => !i.disabled && !i.readOnly && visible(i));
    const pass = inputs.find(i => i.type === 'password');
    let user = input.type !== 'password' ? input : null;
    if (!user && pass) user = inputs.slice(0, inputs.indexOf(pass)).filter(textual).at(-1) ?? null;
    const set = (el, value) => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
      el.focus();
      setter.call(el, value);
      el.dispatchEvent(new Event('input', { bubbles: true }));
      el.dispatchEvent(new Event('change', { bubbles: true }));
    };
    if (user && username) set(user, username);
    if (pass && password) set(pass, password);
  }

  let shown = false;
  function show(p) {
    if (shown) return;
    shown = true;
    send({ type: 'shown' });

    const host = document.createElement('lenopass-prompt');
    const root = host.attachShadow({ mode: 'closed' });
    const update = p.status === 'update';
    root.innerHTML = `
      <style>
        :host { all: initial; }
        .card {
          position: fixed; top: 16px; right: 16px; z-index: 2147483647; width: 320px; box-sizing: border-box;
          background: #1e1e1e; color: #ececf1; border: 1px solid #2e2e2e; border-radius: 14px; padding: 14px;
          box-shadow: 0 12px 40px #00000080; font: 13px/1.4 Inter, "Segoe UI", system-ui, sans-serif;
          animation: in .2s ease-out;
        }
        @keyframes in { from { opacity: 0; transform: translateY(-6px); } }
        .row { display: flex; gap: 10px; align-items: center; }
        img { width: 32px; height: 32px; border-radius: 9px; flex: none; }
        .text { min-width: 0; }
        strong { display: block; font-size: 14px; }
        .sub { color: #8e8e99; font-size: 12px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .actions { display: flex; gap: 8px; justify-content: flex-end; margin-top: 12px; }
        button { font: inherit; border: 0; border-radius: 8px; padding: 7px 14px; cursor: pointer; background: #2a2a2a; color: #ececf1; transition: background .15s; }
        button:hover { background: #333; }
        button.primary { background: #a78bfa; color: #17131f; font-weight: 600; }
        button.primary:hover { background: #b9a2fb; }
        button:disabled { opacity: .6; cursor: default; }
        .error { color: #f87171; }
      </style>
      <div class="card">
        <div class="row">
          <img alt="">
          <div class="text"><strong></strong><div class="sub"></div></div>
        </div>
        <div class="actions"><button class="later">Agora não</button><button class="primary save"></button></div>
      </div>`;
    root.querySelector('img').src = chrome.runtime.getURL('icons/32.png');
    const title = root.querySelector('strong');
    const sub = root.querySelector('.sub');
    const saveButton = root.querySelector('.save');
    const later = root.querySelector('.later');
    title.textContent = update ? 'Atualizar senha no LenoPass?' : 'Salvar login no LenoPass?';
    sub.textContent = p.status === 'locked'
      ? 'Desbloqueie o LenoPass para salvar'
      : `${p.username || 'sem usuário'} · ${p.host}`;
    saveButton.textContent = update ? 'Atualizar' : 'Salvar';

    let timer = setTimeout(close, 45000);
    function close() {
      clearTimeout(timer);
      host.remove();
    }
    later.addEventListener('click', e => {
      if (!e.isTrusted) return;
      send({ type: 'dismiss' });
      close();
    });
    saveButton.addEventListener('click', async e => {
      if (!e.isTrusted) return;
      saveButton.disabled = later.disabled = true;
      const res = await chrome.runtime.sendMessage({ type: 'save' }).catch(() => null);
      if (res?.ok) {
        title.textContent = update ? 'Senha atualizada' : 'Login salvo';
        sub.textContent = `No seu cofre LenoPass · ${p.host}`;
        root.querySelector('.actions').remove();
        clearTimeout(timer);
        timer = setTimeout(close, 1800);
        return;
      }
      saveButton.disabled = later.disabled = false;
      sub.className = 'sub error';
      sub.textContent = res?.error === 'locked'
        ? 'Desbloqueie o LenoPass e clique de novo'
        : res?.error === 'expired' ? 'O pedido expirou. Faça login de novo.' : 'Não foi possível salvar';
    });
    document.documentElement.append(host);
  }
})();
