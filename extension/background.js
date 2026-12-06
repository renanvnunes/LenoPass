// Service worker: pareamento e o "salvar login" (o content script avisa quando um login é enviado; aqui
// consultamos o app e guardamos o pedido até a página seguinte mostrar o aviso).
const HOST = 'com.renan.lenopass';
const FRESH_MS = 2 * 60 * 1000;      // aviso pendente vale por 2 min (login → redirecionamentos → página final)
const USER_MS = 5 * 60 * 1000;       // usuário da etapa 1 (login em duas etapas)

const native = msg => new Promise(resolve =>
  chrome.runtime.sendNativeMessage(HOST, msg, res => resolve(chrome.runtime.lastError || !res ? { error: 'no_host' } : res)));
const getKey = async () => (await chrome.storage.local.get('key')).key ?? null;

// storage.session: some ao fechar o navegador e só o background acessa (as senhas pendentes ficam aqui)
async function getPending(tabId) {
  const k = `p${tabId}`;
  const p = (await chrome.storage.session.get(k))[k];
  return p && Date.now() - p.at < FRESH_MS ? p : null;
}
const setPending = (tabId, p) => chrome.storage.session.set({ [`p${tabId}`]: p });
const clearPending = tabId => chrome.storage.session.remove(`p${tabId}`);
const view = p => ({ status: p.status, username: p.username, host: p.host });

chrome.tabs.onRemoved.addListener(id => chrome.storage.session.remove([`p${id}`, `u${id}`]));

chrome.runtime.onMessage.addListener((msg, sender, reply) => {
  if (sender.id !== chrome.runtime.id) return false;
  const tabId = sender.tab?.id;
  switch (msg?.type) {
    case 'pair':
      pair(msg).then(reply);
      return true;
    case 'username':
      if (tabId != null && msg.username) chrome.storage.session.set({ [`u${tabId}`]: { username: msg.username, at: Date.now() } });
      return false;
    case 'captured':
      if (tabId != null) captured(tabId, msg);
      return false;
    case 'pending':
      if (tabId == null) return false;
      getPending(tabId).then(p => reply(p && !p.shown ? view(p) : null));
      return true;
    case 'shown':
      if (tabId != null) getPending(tabId).then(p => p && setPending(tabId, { ...p, shown: true }));
      return false;
    case 'save':
      if (tabId == null) return false;
      save(tabId).then(reply);
      return true;
    case 'suggest':
      suggest(sender).then(reply);
      return true;
    case 'fillLogin':
      fillLogin(sender, msg.id).then(reply);
      return true;
    case 'show':
      native({ type: 'show' });
      return false;
    case 'dismiss':
      if (tabId != null) clearPending(tabId);
      return false;
  }
  return false;
});

// O pareamento roda aqui, e não no popup: ao clicar em "Permitir" no app, o popup perde o foco e fecha,
// e a resposta (a chave) se perderia junto com ele.
async function pair(msg) {
  const res = await native({ type: 'pair', code: msg.code, browser: msg.browser });
  if (res.key) {
    await chrome.storage.local.set({ key: res.key });
    return { ok: true };
  }
  return res;
}

async function captured(tabId, msg) {
  if (!msg.password) return;
  let username = msg.username ?? '';
  if (!username) {
    const u = (await chrome.storage.session.get(`u${tabId}`))[`u${tabId}`];
    if (u && Date.now() - u.at < USER_MS) username = u.username;
  }
  // Clique + submit do mesmo login chegam juntos: consulta uma vez só
  const prev = await getPending(tabId);
  if (prev && prev.password === msg.password && prev.username === username && Date.now() - prev.at < 5000) return;

  const key = await getKey();
  if (!key) return;
  const res = await native({ type: 'check', key, url: msg.url, username, password: msg.password });
  const status = res.error === 'locked' ? 'locked' : res.status;
  if (!['new', 'update', 'locked'].includes(status)) return; // já está no cofre, app fechado ou não pareado

  let host;
  try { host = new URL(msg.url).hostname; } catch { return; }
  const p = { url: msg.url, host, username, password: msg.password, id: res.id ?? null, status, at: Date.now(), shown: false };
  await setPending(tabId, p);

  // Login sem recarregar a página (SPA): avisa a página atual; ela espera o formulário sumir
  setTimeout(async () => {
    const cur = await getPending(tabId);
    if (cur && !cur.shown && cur.at === p.at)
      chrome.tabs.sendMessage(tabId, { type: 'prompt', ...view(cur) }).catch(() => {});
  }, 1200);
}

async function save(tabId) {
  const p = await getPending(tabId);
  if (!p) return { error: 'expired' };
  const res = await native({ type: 'save', key: await getKey(), url: p.url, username: p.username, password: p.password, id: p.id });
  if (res.status === 'saved') {
    await clearPending(tabId);
    return { ok: true };
  }
  if (res.error === 'locked') {
    await setPending(tabId, { ...p, at: Date.now() }); // dá tempo de desbloquear e clicar de novo
    native({ type: 'show' });
  }
  return res;
}

// Sugestões no campo de login: só os logins do site da aba (o endereço vem do navegador, não da página)
async function suggest(sender) {
  const key = await getKey();
  if (!key || !sender.tab?.url) return null;
  const res = await native({ type: 'logins', key, url: sender.tab.url });
  if (res.error === 'locked') return { locked: true };
  if (res.error) return null; // app fechado ou extensão não pareada: não mostra nada
  return {
    logins: (res.logins ?? []).filter(l => l.match).map(({ id, title, username, icon }) => ({ id, title, username, icon })),
  };
}

async function fillLogin(sender, id) {
  const res = await native({ type: 'get', key: await getKey(), id, url: sender.tab?.url });
  return res.match ? { username: res.username, password: res.password } : null;
}
