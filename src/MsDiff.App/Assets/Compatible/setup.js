// 画面に出さないブラウザでは、画面の更新を待つ処理（requestAnimationFrame）が呼ばれないことがある。待たずに実行する。
window.requestAnimationFrame = callback => {
  const channel = new MessageChannel();
  channel.port1.onmessage = () => callback(performance.now());
  channel.port2.postMessage(null);
  return 0;
};
window.cancelAnimationFrame = () => {};
