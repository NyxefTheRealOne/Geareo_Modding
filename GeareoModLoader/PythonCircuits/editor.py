"""Script editor launched from the Circuit inspector."""

import io
import keyword
import os
from pathlib import Path
import re
import sys
import tempfile
import tokenize
import tkinter as tk
from tkinter import font, messagebox, ttk


STARTER = """from geareo import is_down, press, set_button, stepper, was_pressed, watch


def tick(dt):
    pass
"""

TEMPLATES = {
    "Empty circuit": STARTER,
    "Keyboard to light": """from geareo import is_down, set_button, watch

CHANNEL = "global"
watch(CHANNEL, "key:Space")


def tick(dt):
    set_button(CHANNEL, "light_on", is_down(CHANNEL, "key:Space"))
""",
    "Stepper jog": """from geareo import stepper, was_pressed, watch

CHANNEL = "global"
motor = stepper("My stepper")
target = 0
watch(CHANNEL, "key:Space")


def tick(dt):
    global target
    if motor.angle is not None and was_pressed(CHANNEL, "key:Space"):
        target += 45
        motor.set_speed(90)
        motor.set_target_angle(target)
""",
}

API = {
    "watch": ('watch("global", "key:Space")', "Subscribe before the first tick."),
    "is_down": ('is_down("global", "key:Space")', "Read a held key or message."),
    "was_pressed": ('was_pressed("global", "key:Space")', "Read the rising edge since the last tick."),
    "press": ('press("global", "ready")', "Send a momentary message."),
    "set_button": ('set_button("global", "light_on", True)', "Hold or release a message."),
    "stepper": ('stepper("My stepper")', "Find a bearing by its name or id."),
    "angle": ("motor.angle", "Read the shaft angle in degrees or None."),
    "set_speed": ("motor.set_speed(90)", "Set the maximum speed in degrees per second."),
    "set_target_angle": ("motor.set_target_angle(45)", "Move to an angle relative to the starting pose."),
    "set_rotation_lock": ("motor.set_rotation_lock(True)", "Hold position. False releases the lock."),
}

BACKGROUND = "#131c29"
PANEL = "#1c2838"
FOREGROUND = "#e3ebf5"
MUTED = "#9bb0c9"
ACCENT = "#87bcff"


class ScriptEditor:
    def __init__(self, root, path):
        self.root = root
        self.path = path
        self.original = self.read_file()
        self.encoding = "utf-8"
        self.line_ending = "\n"
        self.baseline = self.decode(self.original)
        self.refresh_id = None

        root.title(f"Geareo Python • {path.name}")
        root.geometry("1000x660")
        root.minsize(720, 440)
        root.configure(background=PANEL)
        root.columnconfigure(0, weight=1)
        root.rowconfigure(1, weight=1)
        root.protocol("WM_DELETE_WINDOW", self.close)

        style = ttk.Style(root)
        style.theme_use("clam")
        style.configure(".", background=PANEL, foreground=FOREGROUND, font=("Segoe UI", 10))
        style.configure("TButton", padding=(9, 5), borderwidth=0, background="#2d4058")
        style.map("TButton", background=[("active", "#405b7a")])
        style.configure("Save.TButton", background=ACCENT, foreground=BACKGROUND)
        style.map("Save.TButton", background=[("active", "#bad8ff")])
        style.configure("Title.TLabel", foreground=FOREGROUND, font=("Segoe UI", 13, "bold"))
        style.configure("Hint.TLabel", foreground=MUTED)
        style.configure("TCombobox", fieldbackground=BACKGROUND, arrowcolor=FOREGROUND, padding=4)
        style.map("TCombobox", fieldbackground=[("readonly", BACKGROUND)],
                  selectbackground=[("readonly", BACKGROUND)], selectforeground=[("readonly", FOREGROUND)])

        toolbar = ttk.Frame(root, padding=(16, 11))
        toolbar.grid(row=0, column=0, sticky="ew")
        ttk.Label(toolbar, text=path.name, style="Title.TLabel").pack(side="left", fill="x", expand=True)
        ttk.Button(toolbar, text="Check syntax", command=self.check).pack(side="right", padx=(8, 0))
        ttk.Button(toolbar, text="Save", command=self.save, style="Save.TButton").pack(side="right")

        content = ttk.Frame(root, padding=(12, 0))
        content.grid(row=1, column=0, sticky="nsew")
        content.columnconfigure(1, weight=1)
        content.rowconfigure(0, weight=1)
        self.gutter = tk.Canvas(content, width=48, background=PANEL, highlightthickness=0)
        self.gutter.grid(row=0, column=0, sticky="ns")
        self.code_font = font.Font(family="Consolas", size=12, root=root)
        self.code = tk.Text(content, wrap="none", undo=True, background=BACKGROUND,
                            foreground=FOREGROUND, insertbackground=FOREGROUND,
                            selectbackground="#365d87", selectforeground=FOREGROUND,
                            font=self.code_font, padx=10, pady=8, borderwidth=0,
                            highlightthickness=0, tabs=(self.code_font.measure("    "),))
        self.code.grid(row=0, column=1, sticky="nsew")
        vertical = ttk.Scrollbar(content, orient="vertical", command=self.code.yview)
        vertical.grid(row=0, column=2, sticky="ns")
        horizontal = ttk.Scrollbar(content, orient="horizontal", command=self.code.xview)
        horizontal.grid(row=1, column=1, sticky="ew")
        self.code.configure(yscrollcommand=lambda first, last: (vertical.set(first, last), self.draw_lines()),
                            xscrollcommand=horizontal.set)
        self.code.insert("1.0", self.baseline)
        self.code.edit_reset()
        self.code.edit_modified(False)
        self.code.mark_set("insert", "1.0")

        for token, color in {"keyword": "#d7a5ff", "string": "#a7e6ac", "comment": "#8fa7bf",
                             "number": "#ffcb90", "api": ACCENT, "operator": "#a6bfda"}.items():
            self.code.tag_configure(token, foreground=color)
        self.code.tag_configure("error", background="#633040", underline=True)
        self.code.tag_raise("sel")

        tools = ttk.Frame(content, padding=(14, 6, 0, 0), width=230)
        tools.grid(row=0, column=3, rowspan=2, sticky="ns")
        ttk.Label(tools, text="Starter templates", style="Title.TLabel").pack(anchor="w")
        self.template = ttk.Combobox(tools, values=list(TEMPLATES), state="readonly", width=23)
        self.template.current(0)
        self.template.pack(fill="x", pady=(8, 4))
        ttk.Button(tools, text="Load template", command=self.load_template).pack(fill="x")
        ttk.Separator(tools).pack(fill="x", pady=16)
        ttk.Label(tools, text="Geareo API", style="Title.TLabel").pack(anchor="w")
        self.api_list = tk.Listbox(tools, height=len(API), background=BACKGROUND,
                                  foreground=FOREGROUND, selectbackground="#365d87",
                                  font=("Consolas", 10), borderwidth=0, highlightthickness=0,
                                  exportselection=False)
        self.api_list.pack(fill="x", pady=(8, 4))
        for name in API:
            self.api_list.insert("end", name)
        self.api_list.bind("<<ListboxSelect>>", self.show_api)
        self.api_list.bind("<Double-Button-1>", self.insert_api)
        self.api_info = ttk.Label(tools, wraplength=198, justify="left")
        self.api_info.pack(anchor="w", pady=5, ipady=3)
        ttk.Button(tools, text="Insert example", command=self.insert_api).pack(fill="x")
        self.api_list.selection_set(0)
        self.show_api()

        footer = ttk.Frame(root, padding=(16, 8))
        footer.grid(row=2, column=0, sticky="ew")
        self.position = ttk.Label(footer, style="Hint.TLabel", width=14, anchor="e")
        self.position.pack(side="right")
        self.status = ttk.Label(footer, style="Hint.TLabel", wraplength=580)
        self.status.pack(side="left", fill="x", expand=True)
        self.status.configure(text="Ctrl+Space completes API names  •  Ctrl+S saves")

        self.code.bind("<<Modified>>", self.modified)
        self.code.bind("<Configure>", lambda event: self.draw_lines())
        self.code.bind("<KeyRelease>", self.update_position)
        self.code.bind("<ButtonRelease-1>", self.update_position)
        self.code.bind("<Return>", self.new_line)
        self.code.bind("<Control-Return>", self.check)
        self.code.bind("<Tab>", self.indent)
        self.code.bind("<Control-space>", self.complete)
        self.completions = tk.Menu(self.code, tearoff=False)
        root.bind("<Control-s>", self.save)
        root.bind("<Control-Return>", self.check)
        self.code.focus_set()
        self.update_position()
        self.highlight()

    def read_file(self):
        try:
            return self.path.read_bytes()
        except FileNotFoundError:
            return None

    def decode(self, contents):
        if contents is None:
            return STARTER
        self.encoding, _ = tokenize.detect_encoding(io.BytesIO(contents).readline)
        source = contents.decode(self.encoding)
        self.line_ending = "\r\n" if "\r\n" in source else "\n"
        return source.replace("\r\n", "\n").replace("\r", "\n")

    def source(self):
        return self.code.get("1.0", "end-1c")

    def modified(self, event):
        if not self.code.edit_modified():
            return
        self.code.edit_modified(False)
        self.code.tag_remove("error", "1.0", "end")
        self.update_position()
        self.draw_lines()
        if self.refresh_id is not None:
            self.root.after_cancel(self.refresh_id)
        self.refresh_id = self.root.after(110, self.highlight)

    def draw_lines(self):
        self.gutter.delete("all")
        index = self.code.index("@0,0")
        while (line := self.code.dlineinfo(index)) is not None:
            self.gutter.create_text(40, line[1], anchor="ne", text=index.split(".")[0],
                                    font=self.code_font, fill=MUTED)
            next_index = self.code.index(f"{index}+1line")
            if next_index == index:
                break
            index = next_index

    def update_position(self, event=None):
        line, column = self.code.index("insert").split(".")
        self.position.configure(text=f"Ln {line}, Col {int(column) + 1}")

    def highlight(self):
        self.refresh_id = None
        for tag in ("keyword", "string", "comment", "number", "api", "operator"):
            self.code.tag_remove(tag, "1.0", "end")
        categories = {tokenize.COMMENT: "comment", tokenize.STRING: "string",
                      tokenize.NUMBER: "number", tokenize.OP: "operator"}
        try:
            tokens = tokenize.generate_tokens(io.StringIO(self.source()).readline)
            for kind, word, start, end, _ in tokens:
                tag = categories.get(kind)
                if kind == tokenize.NAME:
                    tag = "keyword" if keyword.iskeyword(word) else "api" if word in API else None
                if tag:
                    self.code.tag_add(tag, f"{start[0]}.{start[1]}", f"{end[0]}.{end[1]}")
        except (tokenize.TokenError, SyntaxError):
            pass

    def replace_selection(self, text):
        self.code.edit_separator()
        if self.code.tag_ranges("sel"):
            self.code.delete("sel.first", "sel.last")
        self.code.insert("insert", text)
        self.code.edit_separator()
        self.code.see("insert")
        return "break"

    def indent(self, event):
        column = int(self.code.index("insert").split(".")[1])
        return self.replace_selection(" " * (4 - column % 4))

    def new_line(self, event):
        left = self.code.get("insert linestart", "insert")
        leading = re.match(r"[ \t]*", left)[0]
        if left.rstrip().endswith(":"):
            leading += "    "
        return self.replace_selection("\n" + leading)

    def load_template(self):
        if self.source().strip() and self.source() != STARTER:
            if not messagebox.askyesno("Replace editor contents?", "Load the template into this editor? You can undo it with Ctrl+Z.", parent=self.root):
                return
        self.code.edit_separator()
        self.code.replace("1.0", "end-1c", TEMPLATES[self.template.get()])
        self.code.edit_separator()
        self.code.mark_set("insert", "1.0")
        self.code.focus_set()
        self.status.configure(text="Template loaded. Edit the example, then save.")

    def selected_api(self):
        return self.api_list.get(self.api_list.curselection()[0])

    def show_api(self, event=None):
        if self.api_list.curselection():
            example, description = API[self.selected_api()]
            self.api_info.configure(text=f"{example}\n\n{description}")

    def insert_api(self, event=None):
        if self.api_list.curselection():
            self.replace_selection(API[self.selected_api()][0])
            self.code.focus_set()
        return "break"

    def complete(self, event):
        left = self.code.get("insert linestart", "insert")
        match = re.search(r"\w*$", left)
        prefix = match[0]
        member = left[:match.start()].endswith(".")
        options = [name for name in API if name.startswith(prefix)
                   and (not member or API[name][0].startswith("motor."))]
        if not options:
            return "break"

        def finish(name):
            self.code.edit_separator()
            self.code.replace(f"insert-{len(prefix)}c", "insert", name)
            self.code.edit_separator()

        if len(options) == 1:
            finish(options[0])
        else:
            self.completions.delete(0, "end")
            for name in options:
                self.completions.add_command(label=name, command=lambda name=name: finish(name))
            caret = self.code.bbox("insert") or (10, 10, 0, 16)
            try:
                self.completions.tk_popup(self.code.winfo_rootx() + caret[0],
                                          self.code.winfo_rooty() + caret[1] + caret[3])
            finally:
                self.completions.grab_release()
        return "break"

    def check(self, event=None):
        self.code.tag_remove("error", "1.0", "end")
        try:
            compile(self.source(), self.path.name, "exec")
        except SyntaxError as error:
            line = error.lineno or 1
            self.code.tag_add("error", f"{line}.0", f"{line + 1}.0")
            self.code.mark_set("insert", f"{line}.{max(0, (error.offset or 1) - 1)}")
            self.code.see("insert")
            self.update_position()
            self.status.configure(text=f"Line {line} — {error.msg}", foreground="#ff9dad")
        else:
            self.status.configure(text="Syntax is valid.", foreground="#a7e6ac")
        return "break"

    def save(self, event=None):
        source = self.source()
        temporary = None
        try:
            if self.read_file() != self.original:
                messagebox.showwarning("Script changed on disk",
                                       "Another editor changed this file. Copy your edits before reopening it.",
                                       parent=self.root)
                return "break"
            contents = source.replace("\n", self.line_ending).encode(self.encoding)
            with tempfile.NamedTemporaryFile(dir=self.path.parent, delete=False) as handle:
                temporary = Path(handle.name)
                handle.write(contents)
            os.replace(temporary, self.path)
            self.original = contents
            self.baseline = source
            self.status.configure(text="Saved. Restart simulation to reload the script.", foreground="#a7e6ac")
        except (OSError, UnicodeError) as error:
            messagebox.showerror("Could not save script", str(error), parent=self.root)
        finally:
            if temporary is not None:
                temporary.unlink(missing_ok=True)
        return "break"

    def close(self):
        if self.source() != self.baseline:
            save = messagebox.askyesnocancel("Unsaved script", "Save changes before closing?", parent=self.root)
            if save is None:
                return
            if save:
                self.save()
                if self.source() != self.baseline:
                    return
        self.root.destroy()


if __name__ == "__main__":
    window = tk.Tk()
    try:
        ScriptEditor(window, Path(sys.argv[1]))
    except (OSError, UnicodeError, SyntaxError) as error:
        window.withdraw()
        messagebox.showerror("Could not open Python script", str(error), parent=window)
        window.destroy()
    else:
        window.mainloop()
