using Microsoft.JSInterop;

namespace ShiftNote.UI;

/// <summary>
/// Фокус-ловушка модалок (CONCEPT.md §4, §9 п.7): при открытии фокус уходит в диалог,
/// Tab/Shift+Tab не выходят за пределы фокусируемых элементов, Esc доходит до Blazor-обработчика
/// @onkeydown даже если фокус оказался вне диалога, при закрытии фокус возвращается на прежний элемент.
/// Поведение окна/данных не меняет: только доступность и клавиатура.
/// </summary>
public static class ModalFocus
{
    public const string SettingsModalId = "settings-modal";
    public const string NoteFormModalId = "note-form-modal";
    public const string DeleteModalId = "delete-modal";
    // Волна v0.5: окно обеда при старте и панель администратора.
    public const string LunchPromptModalId = "lunch-prompt-modal";
    public const string AdminUsersModalId = "admin-users-modal";

    public static async Task TrapAsync(IJSRuntime? js, string? modalId)
    {
        if (js is null || string.IsNullOrWhiteSpace(modalId)) return;

        try
        {
            await js.InvokeVoidAsync("eval", BuildTrapScript(modalId));
        }
        catch (InvalidOperationException) { }
        catch (OperationCanceledException) { }
        catch (JSDisconnectedException) { }
        catch (JSException) { }
    }

    public static async Task ReleaseAsync(IJSRuntime? js, string? modalId)
    {
        if (js is null || string.IsNullOrWhiteSpace(modalId)) return;

        try
        {
            await js.InvokeVoidAsync("eval", BuildReleaseScript(modalId));
        }
        catch (InvalidOperationException) { }
        catch (OperationCanceledException) { }
        catch (JSDisconnectedException) { }
        catch (JSException) { }
    }

    internal static string BuildTrapScript(string modalId) =>
        TrapScript.Replace("__MODAL_ID__", Escape(modalId), StringComparison.Ordinal);

    internal static string BuildReleaseScript(string modalId) =>
        ReleaseScript.Replace("__MODAL_ID__", Escape(modalId), StringComparison.Ordinal);

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

    private const string TrapScript = """
        (function(){
          var id = '__MODAL_ID__';
          var el = document.getElementById(id);
          if (!el) return;
          if (window.__snModal && window.__snModal.release) { try { window.__snModal.release(); } catch (e) {} }
          var prev = document.activeElement;
          var selector = 'a[href],button:not([disabled]),input:not([disabled]),select:not([disabled]),textarea:not([disabled]),[tabindex]:not([tabindex="-1"])';
          function focusables() {
            return Array.prototype.slice.call(el.querySelectorAll(selector)).filter(function (n) {
              return !n.hasAttribute('hidden') && n.getClientRects().length > 0;
            });
          }
          function onKey(e) {
            if (e.key === 'Escape') {
              if (el.contains(document.activeElement)) return;
              try { el.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })); } catch (err) {}
              return;
            }
            if (e.key !== 'Tab') return;
            if (el.getClientRects().length === 0) return;
            var list = focusables();
            if (list.length === 0) { e.preventDefault(); try { el.focus({ preventScroll: true }); } catch (err) { el.focus(); } return; }
            var first = list[0], last = list[list.length - 1], active = document.activeElement;
            if (e.shiftKey) {
              if (active === first || active === el || !el.contains(active)) { e.preventDefault(); last.focus(); }
            } else if (active === last || !el.contains(active)) {
              e.preventDefault(); first.focus();
            }
          }
          var released = false;
          var api = {
            id: id,
            release: function () {
              if (released) return;
              released = true;
              document.removeEventListener('keydown', onKey, true);
              if (window.__snModal === api) window.__snModal = null;
              try { if (prev && prev.focus && document.contains(prev)) prev.focus(); } catch (e) {}
            }
          };
          window.__snModal = api;
          document.addEventListener('keydown', onKey, true);
          try { el.focus({ preventScroll: true }); } catch (e) { el.focus(); }
        })();
        """;

    private const string ReleaseScript = """
        (function(){
          var id = '__MODAL_ID__';
          var api = window.__snModal;
          if (!api || api.id !== id || !api.release) return;
          api.release();
        })();
        """;
}
