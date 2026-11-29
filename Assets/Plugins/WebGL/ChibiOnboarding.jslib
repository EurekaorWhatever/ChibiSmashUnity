// Web first launch bridge (docs/web-onboarding.md). Used by GameManager.WebOnboarding.cs on WebGL only.
// The page (WebGLTemplates/ChibiClash/TemplateData/onboarding.js) stores the age + language answers in localStorage
// "chibi.pendingOnboarding" as {"v":1,"age":N,"lang":"th"}; the game takes them at startup and marks the browser as
// onboarded ("chibi.onboarded" = "1") once age and language are both known.
mergeInto(LibraryManager.library, {

  // Returns the pending answer JSON (or "") and removes it. The string is allocated with _malloc; IL2CPP frees it.
  ChibiWeb_TakeOnboarding: function () {
    var s = '';
    try {
      s = window.localStorage.getItem('chibi.pendingOnboarding') || '';
      if (s) window.localStorage.removeItem('chibi.pendingOnboarding');
    } catch (e) {
      s = '';
    }
    var size = lengthBytesUTF8(s) + 1;
    var buffer = _malloc(size);
    stringToUTF8(s, buffer, size);
    return buffer;
  },

  // Age and language are saved in the game: never show the HTML first-launch screens again, and let the page hide them.
  ChibiWeb_MarkOnboarded: function () {
    try { window.localStorage.setItem('chibi.onboarded', '1'); } catch (e) { }
    try {
      if (typeof window.ChibiOnboardingApplied === 'function') window.ChibiOnboardingApplied();
    } catch (e) {
      console.warn('ChibiOnboardingApplied failed', e);
    }
  }
});
