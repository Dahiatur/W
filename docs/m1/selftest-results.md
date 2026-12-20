# Self-test results

- Run: 2026-12-20 22:08:41
- OS: Microsoft Windows NT 10.0.26300.0
- Monitors: \\.\DISPLAY1 {X=0,Y=0,Width=1920,Height=1200} primary=True
- Edge window DPI: 120, awareness 2 (2 = per-monitor)
- Widget rect: (1365,30) 525x700

## wallpaper

| Check | Result | Detail |
|---|---|---|
| frame stripped | pass | caption=False thickframe=False |
| hidden from taskbar/Alt-Tab (toolwindow, no appwindow) | pass | toolwin=True appwin=False |
| visible, not minimized, not cloaked | pass | visible=True iconic=False cloaked=False |
| parented to desktop window | pass | parent=WorkerW |
| page insets (Edge's own title bar is clipped away) | info | l8 t36 r7 b8 |
| page area placed at requested rect | pass | want (1365,30) 525x700 got (1365,30) 525x700 |
| window under widget centre right now | info | Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 (widget on top there: False) |
| page renders (PrintWindow capture has content) | pass | 245 distinct colours in sampled pixels |
| wheel scroll changed the page (posted WM_MOUSEWHEEL) | info | 0.0% of sampled pixels changed (real wheel input is in the manual test) |
| repairs restored frame / lost parent | pass | parent=WorkerW caption=False thickframe=False toolwin=True appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x744 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| final probe | info | parent=WorkerW caption=False thickframe=False toolwin=True appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x744 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| restored to normal window | pass | parent=(desktop) caption=True thickframe=True toolwin=False appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(-32000,-32000) 222x48 dpi=120 onTopAtCenter=True atCenter=Chrome_WidgetWin_1 in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |

## icons

| Check | Result | Detail |
|---|---|---|
| frame stripped | pass | caption=False thickframe=False |
| hidden from taskbar/Alt-Tab (toolwindow, no appwindow) | pass | toolwin=True appwin=False |
| visible, not minimized, not cloaked | pass | visible=True iconic=False cloaked=False |
| parented to desktop window | pass | parent=Progman |
| page insets (Edge's own title bar is clipped away) | info | l8 t36 r7 b8 |
| page area placed at requested rect | pass | want (1365,30) 525x700 got (1365,30) 525x700 |
| window under widget centre right now | info | Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 (widget on top there: False) |
| page renders (PrintWindow capture has content) | pass | 252 distinct colours in sampled pixels |
| wheel scroll changed the page (posted WM_MOUSEWHEEL) | info | 0.0% of sampled pixels changed (real wheel input is in the manual test) |
| repairs restored frame / lost parent | pass | parent=Progman caption=False thickframe=False toolwin=True appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x744 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| final probe | info | parent=Progman caption=False thickframe=False toolwin=True appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x744 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| restored to normal window | pass | parent=(desktop) caption=True thickframe=True toolwin=False appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(-32000,-32000) 222x48 dpi=120 onTopAtCenter=True atCenter=Chrome_WidgetWin_1 in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |

## bottom

| Check | Result | Detail |
|---|---|---|
| frame stripped | pass | caption=False thickframe=False |
| hidden from taskbar/Alt-Tab (toolwindow, no appwindow) | pass | toolwin=True appwin=False |
| visible, not minimized, not cloaked | pass | visible=True iconic=False cloaked=False |
| still top-level | pass | parent=(desktop) |
| page insets (Edge's own title bar is clipped away) | info | l8 t36 r7 b7 |
| page area placed at requested rect | pass | want (1365,30) 525x700 got (1365,30) 525x700 |
| window under widget centre right now | info | Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 (widget on top there: False) |
| z-order | info | 0 visible top-level windows below the widget |
| page renders (PrintWindow capture has content) | pass | 243 distinct colours in sampled pixels |
| wheel scroll changed the page (posted WM_MOUSEWHEEL) | info | 0.0% of sampled pixels changed (real wheel input is in the manual test) |
| repairs restored frame / lost parent | pass | parent=(desktop) caption=False thickframe=False toolwin=True appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x743 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| final probe | info | parent=(desktop) caption=False thickframe=False toolwin=True appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x743 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| restored to normal window | pass | parent=(desktop) caption=True thickframe=True toolwin=False appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(-32000,-32000) 222x48 dpi=120 onTopAtCenter=False atCenter=ApplicationFrameWindow in ApplicationFrameWindow fg=Chrome_WidgetWin_1 "Gizmofest" |

## wallpaper-child

| Check | Result | Detail |
|---|---|---|
| frame stripped | pass | caption=False thickframe=False |
| hidden from taskbar/Alt-Tab (toolwindow, no appwindow) | pass | toolwin=True appwin=False |
| visible, not minimized, not cloaked | pass | visible=True iconic=False cloaked=False |
| parented to desktop window | pass | parent=WorkerW |
| page insets (Edge's own title bar is clipped away) | info | l8 t36 r7 b8 |
| page area placed at requested rect | pass | want (1365,30) 525x700 got (1365,30) 525x700 |
| window under widget centre right now | info | Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 (widget on top there: False) |
| page renders (PrintWindow capture has content) | pass | 245 distinct colours in sampled pixels |
| wheel scroll changed the page (posted WM_MOUSEWHEEL) | info | 0.0% of sampled pixels changed (real wheel input is in the manual test) |
| repairs restored frame / lost parent | pass | parent=WorkerW caption=False thickframe=False toolwin=True appwin=False child=True visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x744 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| final probe | info | parent=WorkerW caption=False thickframe=False toolwin=True appwin=False child=True visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x744 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| restored to normal window | pass | parent=(desktop) caption=True thickframe=True toolwin=False appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(-32000,-32000) 222x48 dpi=120 onTopAtCenter=True atCenter=Chrome_WidgetWin_1 in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |

## icons-child

| Check | Result | Detail |
|---|---|---|
| frame stripped | pass | caption=False thickframe=False |
| hidden from taskbar/Alt-Tab (toolwindow, no appwindow) | pass | toolwin=True appwin=False |
| visible, not minimized, not cloaked | pass | visible=True iconic=False cloaked=False |
| parented to desktop window | pass | parent=Progman |
| page insets (Edge's own title bar is clipped away) | info | l8 t36 r7 b8 |
| page area placed at requested rect | pass | want (1365,30) 525x700 got (1365,30) 525x700 |
| window under widget centre right now | info | Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 (widget on top there: False) |
| page renders (PrintWindow capture has content) | pass | 252 distinct colours in sampled pixels |
| wheel scroll changed the page (posted WM_MOUSEWHEEL) | info | 0.0% of sampled pixels changed (real wheel input is in the manual test) |
| repairs restored frame / lost parent | pass | parent=Progman caption=False thickframe=False toolwin=True appwin=False child=True visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x744 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| final probe | info | parent=Progman caption=False thickframe=False toolwin=True appwin=False child=True visible=True iconic=False cloaked=False topmost=False rect=(1357,-6) 540x744 dpi=120 onTopAtCenter=False atCenter=Chrome_RenderWidgetHostHWND in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |
| restored to normal window | pass | parent=(desktop) caption=True thickframe=True toolwin=False appwin=False child=False visible=True iconic=False cloaked=False topmost=False rect=(-32000,-32000) 222x48 dpi=120 onTopAtCenter=True atCenter=Chrome_WidgetWin_1 in Chrome_WidgetWin_1 fg=Chrome_WidgetWin_1 "Gizmofest" |

