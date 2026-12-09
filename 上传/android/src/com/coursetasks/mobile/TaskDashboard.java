package com.coursetasks.mobile;

import android.content.Context;
import android.content.res.Configuration;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.os.Build;
import android.text.Editable;
import android.text.TextWatcher;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.BaseAdapter;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.PopupMenu;
import android.widget.ProgressBar;
import android.widget.TextView;
import java.util.ArrayList;
import java.util.Locale;

final class TaskDashboard extends LinearLayout {
    interface Actions {
        void refresh();
        void login(String platform);
        void open(TaskStore.Item item);
        void complete(TaskStore.Item item);
        void pinWidget();
    }

    private final Actions actions;
    private final Palette palette;
    private final Button refresh, ketangpai, chaoxing, filterButton;
    private final TextView overview, status, empty;
    private final ProgressBar progress;
    private final EditText search;
    private final Rows rows = new Rows();
    private final ArrayList<Object> visible = new ArrayList<>();
    private TaskStore store;
    private TaskStore.Day day;
    private String filter = "all";
    private boolean busy;

    TaskDashboard(Context context, Actions actions) {
        super(context);
        this.actions = actions;
        palette = new Palette(context);
        setOrientation(VERTICAL);
        setBackgroundColor(palette.background);
        setPadding(dp(16), dp(12), dp(16), dp(8));
        setFocusableInTouchMode(true);

        LinearLayout toolbar = new LinearLayout(context);
        toolbar.setGravity(Gravity.CENTER_VERTICAL);
        TextView title = word("课程任务", 25, palette.text, true);
        toolbar.addView(title, new LayoutParams(0, -2, 1));
        refresh = button("同步", true);
        refresh.setOnClickListener(view -> actions.refresh());
        toolbar.addView(refresh);
        Button menu = button("⋮", false);
        menu.setTextSize(22);
        menu.setContentDescription("更多选项");
        menu.setOnClickListener(view -> {
            PopupMenu popup = new PopupMenu(getContext(), menu);
            popup.getMenu().add("添加桌面小组件").setOnMenuItemClickListener(item -> { actions.pinWidget(); return true; });
            popup.show();
        });
        toolbar.addView(menu, separated(-2, dp(46), 6));
        addView(toolbar, new LayoutParams(-1, dp(52)));

        overview = word("", 14, palette.accent, true);
        overview.setPadding(dp(11), dp(10), dp(11), dp(10));
        overview.setBackground(shape(palette.tint, 14));
        addView(overview, below(-1, -2, 8));

        LinearLayout accounts = new LinearLayout(context);
        ketangpai = button("登录课堂派", false);
        chaoxing = button("登录学习通", false);
        ketangpai.setOnClickListener(view -> actions.login(TaskStore.CLASSROOM));
        chaoxing.setOnClickListener(view -> actions.login(TaskStore.CHAOXING));
        accounts.addView(ketangpai, new LayoutParams(0, dp(44), 1));
        LayoutParams second = new LayoutParams(0, dp(44), 1);
        second.leftMargin = dp(8);
        accounts.addView(chaoxing, second);
        addView(accounts, below(-1, -2, 9));

        LinearLayout tools = new LinearLayout(context);
        tools.setGravity(Gravity.CENTER_VERTICAL);
        search = new EditText(context);
        search.setSingleLine();
        search.setHint("搜索任务或课程");
        search.setContentDescription("搜索任务或课程");
        search.setTextColor(palette.text);
        search.setHintTextColor(palette.secondary);
        search.setTextSize(14);
        search.setPadding(dp(11), 0, dp(11), 0);
        search.setBackground(shape(palette.surface, 12));
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence text, int start, int count, int after) { }
            @Override public void onTextChanged(CharSequence text, int start, int before, int count) { rebuild(); }
            @Override public void afterTextChanged(Editable text) { }
        });
        tools.addView(search, new LayoutParams(0, dp(44), 1));
        filterButton = button("全部待办 ▾", false);
        filterButton.setOnClickListener(view -> showFilters());
        tools.addView(filterButton, separated(-2, dp(44), 6));
        addView(tools, below(-1, -2, 9));

        status = word("", 12, palette.secondary, false);
        status.setMaxLines(3);
        status.setEllipsize(TextUtils.TruncateAt.END);
        addView(status, below(-1, -2, 8));
        progress = new ProgressBar(context, null, android.R.attr.progressBarStyleHorizontal);
        progress.setProgressTintList(ColorStateList.valueOf(palette.accent));
        progress.setIndeterminateTintList(ColorStateList.valueOf(palette.accent));
        progress.setVisibility(GONE);
        addView(progress, below(-1, dp(5), 4));

        FrameLayout frame = new FrameLayout(context);
        ListView list = new ListView(context);
        list.setDivider(null);
        list.setClipToPadding(false);
        list.setPadding(0, dp(2), 0, dp(10));
        list.setAdapter(rows);
        frame.addView(list, new FrameLayout.LayoutParams(-1, -1));
        empty = word("", 15, palette.secondary, false);
        empty.setGravity(Gravity.CENTER);
        empty.setPadding(dp(32), dp(36), dp(32), dp(16));
        frame.addView(empty, new FrameLayout.LayoutParams(-1, -2, Gravity.TOP));
        addView(frame, new LayoutParams(-1, 0, 1));
        requestFocus();
    }

    void setState(TaskStore data) {
        store = data;
        ketangpai.setText(data.connected(TaskStore.CLASSROOM) ? "课堂派 · 重登" : "登录课堂派");
        chaoxing.setText(data.connected(TaskStore.CHAOXING) ? "学习通 · 重登" : "登录学习通");
        rebuild();
        if (!busy) {
            if (!data.warnings.isEmpty()) status.setText(TextUtils.join(" · ", data.warnings));
            else if (data.refreshedAt > 0) status.setText("最近同步 " + TaskStore.stamp(data.refreshedAt, "M/d HH:mm"));
            else status.setText("");
            status.setVisibility(status.length() == 0 ? GONE : VISIBLE);
        }
    }

    void setBusy(boolean active) {
        busy = active;
        refresh.setEnabled(!active);
        ketangpai.setEnabled(!active);
        chaoxing.setEnabled(!active);
        progress.setVisibility(active ? VISIBLE : GONE);
        if (active) updateProgress("准备同步", 0, 0);
    }

    void updateProgress(String detail, int completed, int total) {
        status.setVisibility(VISIBLE);
        status.setText(detail);
        progress.setIndeterminate(total <= 0);
        if (total > 0) progress.setProgress((int) Math.round(100.0 * completed / total), true);
    }

    private void showFilters() {
        String[] ids = { "all", TaskStore.CLASSROOM, TaskStore.CHAOXING, "done" };
        String[] labels = { "全部待办", "课堂派", "学习通", "已完成" };
        PopupMenu menu = new PopupMenu(getContext(), filterButton);
        for (int i = 0; i < ids.length; i++) {
            String key = ids[i];
            String label = labels[i];
            menu.getMenu().add(label).setCheckable(true).setChecked(filter.equals(key))
                .setOnMenuItemClickListener(item -> {
                    filter = key;
                    filterButton.setText(label + " ▾");
                    rebuild();
                    return true;
                });
        }
        menu.show();
    }

    private void rebuild() {
        if (store == null) return;
        day = new TaskStore.Day();
        int late = 0, today = 0;
        for (TaskStore.Item task : store.tasks) if (!store.done.contains(task.id)) {
            if (day.group(task) == 0) late++;
            if (day.group(task) == 1) today++;
        }
        overview.setText((store.tasks.size() - completedTasks()) + " 项待办   ·   逾期 " + late + "   ·   今日 " + today);
        final boolean completed = "done".equals(filter);
        final String query = search.getText().toString().trim().toLowerCase(Locale.ROOT);
        visible.clear();
        int section = -1;
        for (TaskStore.Item item : store.sorted(completed, day)) {
            if (!completed && !"all".equals(filter) && !filter.equals(item.platform)) continue;
            if (!query.isEmpty() && !(item.title + " " + item.course + " " + item.category)
                .toLowerCase(Locale.ROOT).contains(query)) continue;
            int group = day.group(item);
            if (section != group) {
                visible.add(TaskStore.GROUPS[group]);
                section = group;
            }
            visible.add(item);
        }
        rows.notifyDataSetChanged();
        empty.setVisibility(visible.isEmpty() ? VISIBLE : GONE);
        empty.setText(completed ? "暂无已完成任务" :
            store.connected(TaskStore.CLASSROOM) || store.connected(TaskStore.CHAOXING)
            ? "没有匹配的待办" : "登录课堂派或学习通后，这里会显示待办。");
    }

    private int completedTasks() {
        int count = 0;
        for (TaskStore.Item item : store.tasks) if (store.done.contains(item.id)) count++;
        return count;
    }

    private final class Rows extends BaseAdapter {
        @Override public int getCount() { return visible.size(); }
        @Override public Object getItem(int position) { return visible.get(position); }
        @Override public long getItemId(int position) { return position; }
        @Override public int getViewTypeCount() { return 2; }
        @Override public int getItemViewType(int position) { return getItem(position) instanceof String ? 0 : 1; }
        @Override public boolean isEnabled(int position) { return getItemViewType(position) == 1; }
        @Override public View getView(int position, View prior, ViewGroup parent) {
            Object model = getItem(position);
            if (model instanceof String) {
                TextView label = prior instanceof TextView ? (TextView)prior : word("", 14, palette.text, true);
                label.setPadding(dp(3), dp(14), 0, dp(6));
                label.setText((String)model);
                if (Build.VERSION.SDK_INT >= 28) label.setAccessibilityHeading(true);
                return label;
            }
            Row row = prior instanceof Row ? (Row)prior : new Row();
            row.bind((TaskStore.Item)model);
            return row;
        }
    }

    private final class Row extends LinearLayout {
        final CheckBox done;
        final TextView title, detail, due, destination;
        TaskStore.Item item;

        Row() {
            super(TaskDashboard.this.getContext());
            setOrientation(VERTICAL);
            setPadding(0, 0, 0, dp(6));
            LinearLayout card = new LinearLayout(getContext());
            card.setGravity(Gravity.CENTER_VERTICAL);
            card.setBackground(shape(palette.surface, 14));
            done = new CheckBox(getContext());
            done.setButtonTintList(ColorStateList.valueOf(palette.accent));
            done.setPadding(dp(7), 0, 0, 0);
            done.setOnClickListener(view -> actions.complete(item));
            card.addView(done, new LayoutParams(dp(44), dp(48)));

            LinearLayout body = new LinearLayout(getContext());
            body.setGravity(Gravity.CENTER_VERTICAL);
            body.setPadding(0, dp(9), dp(10), dp(9));
            body.setBackground(ripple(Color.TRANSPARENT, palette.tint, 12));
            body.setOnClickListener(view -> actions.open(item));
            LinearLayout names = new LinearLayout(getContext());
            names.setOrientation(VERTICAL);
            title = word("", 14, palette.text, true);
            title.setMaxLines(2);
            title.setEllipsize(TextUtils.TruncateAt.END);
            detail = word("", 11, palette.secondary, false);
            detail.setSingleLine();
            detail.setEllipsize(TextUtils.TruncateAt.END);
            names.addView(title);
            names.addView(detail, below(-1, -2, 3));
            body.addView(names, new LayoutParams(0, -2, 1));
            LinearLayout times = new LinearLayout(getContext());
            times.setOrientation(VERTICAL);
            due = word("", 11, palette.secondary, false);
            destination = word("", 11, palette.accent, true);
            due.setGravity(Gravity.END);
            destination.setGravity(Gravity.END);
            times.addView(due);
            times.addView(destination, below(-1, -2, 3));
            body.addView(times, separated(-2, -2, 7));
            card.addView(body, new LayoutParams(0, -2, 1));
            addView(card, new LayoutParams(-1, -2));
        }

        void bind(TaskStore.Item next) {
            item = next;
            boolean checked = store.done.contains(item.id);
            done.setChecked(checked);
            done.setContentDescription((checked ? "恢复待办 " : "标记完成 ") + item.title);
            title.setText(item.title);
            detail.setText(TaskStore.label(item.platform) + (item.course.isEmpty() ? "" : " · " + item.course)
                + (item.category.isEmpty() ? "" : " · " + item.category));
            due.setText(day.due(item));
            due.setTextColor(!checked && day.group(item) == 0 ? palette.urgent : palette.secondary);
            destination.setText(item.destination + " ↗");
        }
    }

    private TextView word(String text, int size, int color, boolean bold) {
        TextView label = new TextView(getContext());
        label.setText(text);
        label.setTextColor(color);
        label.setTextSize(size);
        if (bold) label.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        return label;
    }

    private Button button(String label, boolean primary) {
        Button button = new Button(getContext());
        button.setText(label);
        button.setTextSize(13);
        button.setTextColor(primary ? palette.onAccent : palette.accent);
        button.setMinHeight(dp(44));
        button.setMinimumHeight(dp(44));
        button.setMinWidth(dp(44));
        button.setMinimumWidth(dp(44));
        button.setAllCaps(false);
        button.setPadding(dp(12), 0, dp(12), 0);
        button.setBackground(ripple(primary ? palette.accent : palette.tint, primary ? 0x35FFFFFF : 0x22777799, 14));
        return button;
    }

    private GradientDrawable shape(int color, int radius) {
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(color);
        shape.setCornerRadius(dp(radius));
        return shape;
    }
    private RippleDrawable ripple(int color, int touch, int radius) {
        return new RippleDrawable(ColorStateList.valueOf(touch), shape(color, radius), shape(Color.WHITE, radius));
    }
    private LayoutParams below(int width, int height, int gap) {
        LayoutParams params = new LayoutParams(width, height);
        params.topMargin = dp(gap);
        return params;
    }
    private LayoutParams separated(int width, int height, int gap) {
        LayoutParams params = new LayoutParams(width, height);
        params.leftMargin = dp(gap);
        return params;
    }
    private int dp(int amount) { return Math.round(amount * getResources().getDisplayMetrics().density); }

    private static final class Palette {
        final int background, surface, text, secondary, accent, onAccent, tint, urgent;
        Palette(Context context) {
            boolean dark = (context.getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK)
                == Configuration.UI_MODE_NIGHT_YES;
            background = dark ? 0xff101720 : 0xfff2f5fa;
            surface = dark ? 0xff202937 : 0xffffffff;
            text = dark ? 0xffecf1fa : 0xff172233;
            secondary = dark ? 0xffafbed0 : 0xff516176;
            urgent = dark ? 0xffffaaa3 : 0xffa43832;
            int dynamic = Build.VERSION.SDK_INT >= 31 ? context.getResources().getIdentifier(
                dark ? "system_accent1_200" : "system_accent1_700", "color", "android") : 0;
            accent = dynamic != 0 ? context.getColor(dynamic) : dark ? 0xffbed2ff : 0xff405e9a;
            onAccent = dark ? 0xff16233a : 0xffffffff;
            tint = Color.rgb((Color.red(accent) + 7 * Color.red(surface)) / 8,
                (Color.green(accent) + 7 * Color.green(surface)) / 8, (Color.blue(accent) + 7 * Color.blue(surface)) / 8);
        }
    }
}
