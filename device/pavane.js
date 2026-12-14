const CREATE_CHANNEL_RVA = 0x1CDBEA0;
const GRPC_SECURE_OFFSET = 0x20;
const USER_AGENT = 'Mozilla/5.0 (Linux; Android 13) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36';

function hookIl2cpp(module) {
  Interceptor.attach(module.base.add(CREATE_CHANNEL_RVA), {
    onEnter(args) {
      args[0].add(GRPC_SECURE_OFFSET).writeU8(0);
    }
  });
  send('il2cpp hooks ready');
}

const waitForIl2cpp = setInterval(() => {
  const module = Process.enumerateModules().find(m => m.name.indexOf('il2cpp') >= 0 && m.size > 0);
  if (module) {
    clearInterval(waitForIl2cpp);
    hookIl2cpp(module);
  }
}, 30);

Java.perform(() => {
  const AgreementProvider = Java.use('com.dena.lcx.sdk.internal.core.extras.agreement.AgreementProvider');
  AgreementProvider.checkAgreement.implementation = function () {
    try { this.onChecked(); } catch (e) { }
  };
  AgreementProvider.showAgreementDialog.implementation = function () {
    try { this.onChecked(); } catch (e) { }
  };
  AgreementProvider.hasNewAgreement.implementation = () => false;
  AgreementProvider.agreementAccepted.implementation = () => true;

  Java.use('android.webkit.WebSettings').getDefaultUserAgent.implementation = () => USER_AGENT;

  const RuntimeException = Java.use('java.lang.RuntimeException');
  for (const overload of Java.use('android.webkit.WebView').$init.overloads) {
    overload.implementation = function () {
      throw RuntimeException.$new('WebView disabled by Pavane');
    };
  }

  const WebViewPlugin = Java.use('unity.plugin.WebViewPlugin');
  for (const name of ['create', 'loadUrl', 'setMargins', 'setTextZoom', 'setVisible', 'clearCache', 'clearCookies', 'saveCookies', 'destroy']) {
    for (const overload of WebViewPlugin[name].overloads) {
      overload.implementation = function () { };
    }
  }
  WebViewPlugin.IsInitialized.implementation = () => true;

  send('java hooks ready');
});
