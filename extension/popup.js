// Popup da extensão: fala com o app LenoPass desktop (native messaging). Não guarda senhas: pede ao app na hora.
const HOST = 'com.renan.lenopass';
const view = document.getElementById('view');
let key = null;
let tab = null;
let toastTimer = 0;

const ICONS = {
  user: '<svg viewBox="0 0 24 24"><path d="M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2"/><circle cx="12" cy="7" r="4"/></svg>',
  key: '<svg viewBox="0 0 24 24"><circle cx="7.5" cy="15.5" r="5.5"/><path d="m21 2-9.6 9.6M15.5 7.5l3 3L22 7l-3-3"/></svg>',
  fill: '<svg viewBox="0 0 24 24"><path d="M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4M10 17l5-5-5-5M15 12H3"/></svg>',
};

function native(msg) {
  return new Promise(resolve => {
    chrome.runtime.sendNativeMessage(HOST, msg, res => {
      resolve(chrome.runtime.lastError || !res ? { error: 'no_host' } : res);
    });
  });
}

function el(tag, props = {}, ...children) {
  const node = Object.assign(document.createElement(tag), props);
  for (const c of children) if (c != null) node.append(c);
  return node;
}

function button(label, onClick, primary = false) {
  return el('button', { className: primary ? 'primary' : '', textContent: label, onclick: onClick });
}

function iconButton(svg, title, onClick) {
  const b = el('button', { className: 'icon', title, onclick: e => { e.stopPropagation(); onClick(); } });
  b.innerHTML = svg; // SVG fixo deste arquivo, nunca dados do cofre
  return b;
}

function toast(text, error = false) {
  const t = document.getElementById('toast');
  t.textContent = text;
  t.className = error ? 'error' : '';
  t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => (t.hidden = true), 2500);
}

function message(title, text, actions = [], extra = null) {
  view.replaceChildren(el('div', { className: 'message' },
    el('h1', { textContent: title }),
    el('p', { textContent: text }),
    extra,
    actions.length ? el('div', { className: 'actions' }, ...actions) : null));
}

function hostOf(url) {
  try {
    const u = new URL(url);
    return u.protocol === 'https:' || u.protocol === 'http:' ? u.hostname : null;
  } catch { return null; }
}

function browserName() {
  const brands = navigator.userAgentData?.brands?.map(b => b.brand) ?? [];
  return brands.find(b => !/chromium|not.?a.?brand/i.test(b)) ?? 'Navegador';
}

// ───────────── Fluxo ─────────────

async function init() {
  [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  ({ key = null } = await chrome.storage.local.get('key'));
  route(await native({ type: 'status', key }));
}

function route(res) {
  document.getElementById('account').textContent = res.email ?? '';
  if (res.status === 'unlocked') return showLogins();
  switch (res.error ?? res.status) {
    case 'no_host':
      return message('LenoPass não encontrado',
        'Instale o LenoPass desktop (versão 0.4 ou mais nova) e abra-o uma vez: ele se registra no navegador sozinho.');
    case 'not_running':
      return message('LenoPass está fechado', 'Abra o app para usar suas senhas no navegador.',
        [button('Abrir LenoPass', openApp, true)]);
    case 'not_paired':
      chrome.storage.local.remove('key');
      return message('Conectar ao LenoPass',
        'Na primeira vez, o app pede para você confirmar a conexão com este navegador.',
        [button('Conectar', pair, true)]);
    case 'locked':
      return message('Cofre bloqueado', 'Desbloqueie o LenoPass para preencher logins.',
        [button('Tentar de novo', init), button('Abrir LenoPass', openApp, true)]);
    default:
      return message('Algo deu errado', `O app respondeu: ${res.error ?? 'resposta inesperada'}.`, [button('Tentar de novo', init)]);
  }
}

async function openApp() {
  const res = await native({ type: 'show' });
  if (res.error) route(res);
  else window.close(); // o app vem para a frente
}

async function pair() {
  const code = String(crypto.getRandomValues(new Uint32Array(1))[0] % 1_000_000).padStart(6, '0');
  message('Confirme no LenoPass', 'O app vai mostrar um código. Permita só se for este:', [],
    el('div', { className: 'code', textContent: `${code.slice(0, 3)} ${code.slice(3)}` }));
  // O pedido roda no service worker: se este popup fechar, a conexão termina mesmo assim
  const res = await chrome.runtime.sendMessage({ type: 'pair', code, browser: browserName() });
  if (res?.ok) return init();
  if (res?.error === 'denied') {
    return message('Conexão recusada', 'O pedido foi recusado no app (ou o tempo acabou).', [button('Tentar de novo', pair, true)]);
  }
  route(res ?? { error: 'no_host' });
}

// ───────────── Logins ─────────────

let searchTimer = 0;
let current = [];

async function showLogins() {
  const host = hostOf(tab?.url);
  const search = el('input', { type: 'search', placeholder: 'Buscar no cofre', autofocus: true });
  const title = el('div', { className: 'section', textContent: host ? `Logins de ${host}` : 'Busque um login' });
  const list = el('ul');
  view.replaceChildren(search, title, list);
  search.focus();

  const load = async query => {
    const res = await native({ type: 'logins', key, url: tab?.url, query });
    if (res.error) return route(res);
    current = res.logins ?? [];
    title.textContent = query ? 'Resultados' : host ? `Logins de ${host}` : 'Busque um login';
    renderList(list, query);
  };
  search.addEventListener('input', () => {
    clearTimeout(searchTimer);
    searchTimer = setTimeout(() => load(search.value.trim()), 150);
  });
  // Enter preenche o primeiro login do site
  search.addEventListener('keydown', e => {
    if (e.key === 'Enter') {
      const first = current.find(l => l.match);
      if (first) fill(first);
    }
  });
  if (host) await load('');
  else list.replaceChildren(el('li', { className: 'empty', textContent: 'Esta aba não é um site.' }));
}

function renderList(list, query) {
  if (current.length === 0) {
    list.replaceChildren(el('li', {
      className: 'empty',
      textContent: query ? 'Nada encontrado.' : 'Nenhum login salvo para este site. Use a busca.',
    }));
    return;
  }
  list.replaceChildren(...current.map(login => {
    const avatar = el('div', { className: login.icon ? 'avatar icon' : 'avatar' });
    if (login.icon) avatar.append(el('img', { src: `data:image/png;base64,${login.icon}`, alt: '' }));
    else avatar.textContent = (login.title || '?').slice(0, 1).toUpperCase();

    const actions = el('div', { className: 'row-actions' },
      login.match ? iconButton(ICONS.fill, 'Preencher', () => fill(login)) : null,
      iconButton(ICONS.user, 'Copiar usuário', () => copy(login, 'username')),
      iconButton(ICONS.key, 'Copiar senha', () => copy(login, 'password')));

    const item = el('li', { className: login.match ? 'fillable' : '', title: login.match ? 'Preencher' : login.url },
      avatar,
      el('div', { className: 'info' },
        el('strong', { textContent: login.title }),
        el('span', { className: 'muted', textContent: login.username || login.url })),
      actions);
    if (login.match) item.onclick = () => fill(login);
    return item;
  }));
}

async function get(login) {
  // Confere de novo o site da aba agora (pode ter navegado com o popup aberto)
  [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  const res = await native({ type: 'get', key, id: login.id, url: tab?.url });
  if (res.error) {
    route(res);
    return null;
  }
  return res;
}

async function fill(login) {
  const cred = await get(login);
  if (!cred) return;
  if (!cred.match) return toast('Este login não é deste site: só dá para copiar.', true);
  try {
    const [result] = await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      func: fillPage,
      args: [cred.username, cred.password],
    });
    if (!result?.result?.user && !result?.result?.pass) return toast('Nenhum campo de login nesta página.', true);
    window.close();
  } catch {
    toast('Não dá para preencher nesta página.', true);
  }
}

async function copy(login, field) {
  const cred = await get(login);
  if (!cred) return;
  await navigator.clipboard.writeText(cred[field] ?? '');
  toast(field === 'password' ? 'Senha copiada' : 'Usuário copiado');
}

// Roda dentro da página (injetado só quando o usuário pede). Não pode usar nada de fora desta função.
function fillPage(username, password) {
  const visible = i => i.getClientRects().length > 0 && getComputedStyle(i).visibility !== 'hidden';
  const inputs = [...document.querySelectorAll('input')].filter(i => !i.disabled && !i.readOnly && visible(i));
  const textual = i => ['text', 'email', 'tel', ''].includes(i.type);
  const pass = inputs.find(i => i.type === 'password');

  let user = null;
  if (pass) {
    const before = inputs.slice(0, inputs.indexOf(pass)).filter(textual);
    const sameForm = before.filter(i => i.form && i.form === pass.form);
    user = (sameForm.length ? sameForm : before).at(-1) ?? null;
  } else {
    // Login em duas etapas: primeiro só o usuário
    const hint = i => `${i.name} ${i.id} ${i.autocomplete} ${i.placeholder}`;
    user = inputs.find(i => textual(i) && /user|email|login|cpf|account|conta|usu/i.test(hint(i))) ?? inputs.find(textual) ?? null;
  }

  // Setter nativo + eventos: funciona também em páginas React/Vue
  const set = (input, value) => {
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
    input.focus();
    setter.call(input, value);
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  };
  if (user && username) set(user, username);
  if (pass && password) set(pass, password);
  return { user: !!(user && username), pass: !!(pass && password) };
}

init();
