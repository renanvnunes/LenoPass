// O pareamento roda aqui, e não no popup: ao clicar em "Permitir" no app, o popup perde o foco e fecha,
// e a resposta (a chave) se perderia junto com ele.
const HOST = 'com.renan.lenopass';

chrome.runtime.onMessage.addListener((msg, sender, reply) => {
  if (sender.id !== chrome.runtime.id || msg?.type !== 'pair') return false;
  chrome.runtime.sendNativeMessage(HOST, { type: 'pair', code: msg.code, browser: msg.browser }, async res => {
    if (chrome.runtime.lastError || !res) {
      reply({ error: 'no_host' });
      return;
    }
    if (res.key) await chrome.storage.local.set({ key: res.key });
    reply(res.key ? { ok: true } : res);
  });
  return true; // resposta assíncrona
});
