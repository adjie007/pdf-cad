"""Jendela utama Pdf CAD (Tkinter)."""
import queue
import shutil
import sys
import tempfile
import threading
import tkinter as tk
from pathlib import Path
from tkinter import filedialog, messagebox, ttk

from PIL import Image, ImageTk
from tkinterdnd2 import DND_FILES, TkinterDnD

import archive
import converter
import pdfpage
import updater

NAVY, ORANGE, INK, MUTED = "#14324f", "#ff8a1f", "#1f2937", "#6b7280"
LINE, CANVAS, WHITE = "#e2e8f0", "#f1f5f9", "#ffffff"
# Aset ikut tertanam di exe; PyInstaller mengekstraknya ke sys._MEIPASS.
ASSETS = Path(getattr(sys, "_MEIPASS", Path(__file__).resolve().parent.parent)) / "assets"


class App(TkinterDnD.Tk):
    def __init__(self, initial=None):
        super().__init__()
        self.withdraw()
        self.unit = self.winfo_fpixels("1i") / 96  # faktor DPI
        self.title(f"Pdf CAD {updater.VERSION}")
        self.geometry(f"{self.px(1140)}x{self.px(760)}")
        self.minsize(self.px(500), self.px(700))  # cukup sempit untuk layar terbagi
        self.configure(bg=WHITE)
        self.option_add("*Font", ("Segoe UI", 10))
        self.iconbitmap(default=str(ASSETS / "logo.ico"))

        self.pdf = self.extracted = self.page = self.area = self.detected = None
        self.photo = self.drag = None
        self.shown = 0
        self.busy = False
        self.jobs = queue.Queue()
        self.page_number = tk.StringVar(value="1")
        self.scale = tk.StringVar(value="1")
        self.crop_on = tk.BooleanVar(value=True)
        self.selection = tk.StringVar()
        self.included = tk.BooleanVar()
        self.page_count = 0
        self.format = tk.StringVar(value="dwg")
        self.status = tk.StringVar(value="Pilih file PDF atau arsip (ZIP, RAR, 7z) untuk memulai.")
        self.controls = []

        self.selection.trace_add("write", lambda *_: self._sync_included())
        self._header()
        self._status_bar()
        self._sidebar()
        self._preview()
        self.protocol("WM_DELETE_WINDOW", self._close)
        self.after(100, self._poll)
        self._splash(initial)

    def px(self, value):
        return round(value * self.unit)

    # ---- tata letak ----
    def _splash(self, initial):
        splash = tk.Toplevel(self)
        splash.overrideredirect(True)
        splash.attributes("-topmost", True)
        image = ImageTk.PhotoImage(Image.open(ASSETS / "splash.png"))
        label = tk.Label(splash, image=image, borderwidth=0)
        label.image = image
        label.pack()
        x = (self.winfo_screenwidth() - image.width()) // 2
        y = (self.winfo_screenheight() - image.height()) // 2
        splash.geometry(f"+{x}+{y}")

        def done():
            splash.destroy()
            self.deiconify()
            if initial:
                self.open_path(initial)
            self.check_update(manual=False)

        self.after(1200, done)

    def _header(self):
        header = tk.Frame(self, bg=NAVY, height=self.px(64))
        header.pack(side="top", fill="x")
        header.pack_propagate(False)
        tk.Button(header, text="\u2630", command=self.toggle_sidebar, bg=NAVY, fg=WHITE, relief="flat",
                  borderwidth=0, activebackground="#24486e", activeforeground=WHITE, cursor="hand2",
                  font=("Segoe UI Symbol", 14), width=3).pack(side="left", fill="y")
        logo = Image.open(ASSETS / "logo.png").resize((self.px(36), self.px(36)), Image.Resampling.LANCZOS)
        self.logo = ImageTk.PhotoImage(logo)
        tk.Label(header, image=self.logo, bg=NAVY).pack(side="left", padx=self.px(12))
        names = tk.Frame(header, bg=NAVY)
        names.pack(side="left")
        tk.Label(names, text="Pdf CAD", bg=NAVY, fg=WHITE, font=("Segoe UI Semibold", 15)).pack(anchor="w")
        tk.Label(names, text="PDF ke DWG dan DXF", bg=NAVY, fg="#b9c9d9",
                 font=("Segoe UI", 8)).pack(anchor="w")

    def _button(self, parent, text, command, back=WHITE, fore=INK, bold=False):
        button = tk.Button(parent, text=text, command=command, bg=back, fg=fore, activebackground=LINE,
                           # Tk di Windows tidak menggambar highlight, jadi tombol putih memakai tepi solid.
                           relief="solid" if back == WHITE else "flat", borderwidth=1 if back == WHITE else 0,
                           cursor="hand2", pady=self.px(6),
                           font=("Segoe UI Semibold" if bold else "Segoe UI", 10))
        self.controls.append(button)
        return button

    def _caption(self, parent, text):
        tk.Label(parent, text=text.upper(), bg=WHITE, fg=MUTED, font=("Segoe UI Semibold", 8)
                 ).pack(anchor="w", pady=(self.px(10), self.px(4)))

    def _segments(self, parent, variable, choices, command=None):
        row = tk.Frame(parent, bg=LINE, padx=1, pady=1)
        row.pack(fill="x", pady=(0, self.px(6)))
        for column, (text, value) in enumerate(choices):
            radio = tk.Radiobutton(row, text=text, value=value, variable=variable, indicatoron=False,
                                   command=command, bg=WHITE, fg=INK, selectcolor=NAVY, relief="flat",
                                   borderwidth=0, cursor="hand2", pady=self.px(6))
            radio.grid(row=0, column=column, sticky="nsew")
            row.columnconfigure(column, weight=1, uniform="segment")
            self.controls.append(radio)
            # Teks putih untuk pilihan aktif.
            paint = (lambda r=radio, v=value: r.config(fg=WHITE if variable.get() == v else INK,
                                                       activeforeground=INK))
            variable.trace_add("write", lambda *_, p=paint: p())
            paint()

    def _sidebar(self):
        side = tk.Frame(self, bg=WHITE, width=self.px(280), padx=self.px(18), pady=self.px(16))
        side.pack(side="left", fill="y")
        side.pack_propagate(False)
        divider = tk.Frame(self, bg=LINE, width=1)
        divider.pack(side="left", fill="y")
        self.sidebar = (side, divider)
        self.bind("<Control-b>", lambda _e: self.toggle_sidebar())

        self._button(side, "Buka PDF atau arsip", self.open_dialog, NAVY, WHITE).pack(fill="x")

        self._caption(side, "Halaman")
        row = tk.Frame(side, bg=WHITE)
        row.pack(fill="x")
        self.spin = ttk.Spinbox(row, from_=1, to=9999, width=5, textvariable=self.page_number,
                                command=self.load_page)
        self.spin.pack(side="left")
        self.spin.bind("<Return>", lambda _e: self.load_page())
        self.controls.append(self.spin)
        self.total = tk.Label(row, text="", bg=WHITE, fg=MUTED)
        self.total.pack(side="left", padx=self.px(8))
        self._button(row, "Tampilkan", self.load_page).pack(side="right")

        self._caption(side, "Halaman diekspor (contoh: 1,3,5-8)")
        entry = ttk.Entry(side, textvariable=self.selection)
        entry.pack(fill="x")
        check = tk.Checkbutton(side, text="Sertakan halaman yang tampil", variable=self.included,
                               command=self._toggle_included, bg=WHITE, activebackground=WHITE)
        check.pack(anchor="w", pady=(self.px(4), 0))
        self.controls += [entry, check]

        self._caption(side, "Frame dan kop")
        self._segments(side, self.crop_on, (("Hapus", True), ("Pertahankan", False)), self._draw_area)
        self._button(side, "Deteksi ulang area", self.reset_area).pack(fill="x")

        self._caption(side, "Format keluaran")
        self._segments(side, self.format, (("DWG", "dwg"), ("DXF", "dxf")))
        row = tk.Frame(side, bg=WHITE)
        row.pack(fill="x", pady=(self.px(8), 0))
        tk.Label(row, text="FAKTOR SKALA", bg=WHITE, fg=MUTED, font=("Segoe UI Semibold", 8)).pack(side="left")
        entry = ttk.Entry(row, width=9, textvariable=self.scale)
        entry.pack(side="right")
        self.controls.append(entry)

        tk.Label(side, text=f"Versi {updater.VERSION}", bg=WHITE, fg=MUTED).pack(side="bottom")
        for text, command, back, fore, bold in (
                ("Periksa pembaruan", lambda: self.check_update(manual=True), WHITE, INK, False),
                ("Ekspor pilihan ke 1 file", self.export_selected, WHITE, INK, False),
                ("Ekspor halaman ini", self.export_page, ORANGE, NAVY, True)):
            self._button(side, text, command, back, fore, bold).pack(side="bottom", fill="x", pady=self.px(3))

    def toggle_sidebar(self):
        if self.sidebar[0].winfo_manager():
            for widget in self.sidebar:
                widget.pack_forget()
        else:
            for widget in self.sidebar:
                widget.pack(side="left", fill="y", before=self.canvas)

    def _status_bar(self):
        bar = tk.Frame(self, bg=WHITE, padx=self.px(14), pady=self.px(6))
        bar.pack(side="bottom", fill="x")
        self.progress = ttk.Progressbar(bar, mode="indeterminate", length=self.px(160))
        tk.Label(bar, textvariable=self.status, bg=WHITE, fg=MUTED, anchor="w"
                 ).pack(side="left", fill="x", expand=True)

    def _preview(self):
        self.canvas = tk.Canvas(self, bg=CANVAS, highlightthickness=0, cursor="crosshair")
        self.canvas.pack(side="left", fill="both", expand=True)
        self.canvas.bind("<Configure>", lambda _e: self._place())
        self.canvas.bind("<Button-1>", self._press)
        self.canvas.bind("<B1-Motion>", self._move)
        self.canvas.bind("<ButtonRelease-1>", self._release)
        self.canvas.drop_target_register(DND_FILES)
        self.canvas.dnd_bind("<<Drop>>", lambda event: self.open_path(self.tk.splitlist(event.data)[0]))

    # ---- pekerjaan latar belakang ----
    def _start(self, message, task, done):
        self.busy = True
        self.status.set(message)
        self.progress.pack(side="right")
        self.progress.start(12)
        for widget in self.controls:
            widget.state(["disabled"]) if isinstance(widget, ttk.Widget) else widget.config(state="disabled")

        def run():
            try:
                self.jobs.put((done, task(), None))
            except Exception as error:  # ditampilkan ke pengguna di thread GUI
                self.jobs.put((done, None, error))

        threading.Thread(target=run, daemon=True).start()

    def _report(self, message):
        self.jobs.put((None, message, None))

    def _poll(self):
        while not self.jobs.empty():
            done, result, error = self.jobs.get()
            if done is None:
                self.status.set(result)
                continue
            self.busy = False
            self.progress.stop()
            self.progress.pack_forget()
            for widget in self.controls:
                widget.state(["!disabled"]) if isinstance(widget, ttk.Widget) else widget.config(state="normal")
            if error:
                self.status.set("Gagal.")
                messagebox.showerror("Gagal", str(error))
            else:
                done(result)
        self.after(100, self._poll)

    # ---- membuka file ----
    def open_dialog(self):
        path = filedialog.askopenfilename(
            title="Pilih PDF atau arsip",
            filetypes=[("PDF atau arsip", "*.pdf *.zip *.rar *.7z"), ("PDF", "*.pdf")])
        if path:
            self.open_path(path)

    def open_path(self, path):
        if self.busy:
            return
        if not archive.is_archive(path):
            self._drop_extracted()
            self._set_pdf(path, Path(path).name)
            return
        folder = tempfile.mkdtemp(prefix="pdfcad_arsip_")

        def task():
            try:
                return archive.extract(path, folder)
            except Exception:
                shutil.rmtree(folder, ignore_errors=True)
                raise

        def done(files):
            chosen = files[0] if len(files) == 1 else self._choose(files)
            if not chosen:
                shutil.rmtree(folder, ignore_errors=True)
                self.status.set("Tidak ada PDF yang dipilih.")
                return
            self._drop_extracted()
            self.extracted = folder
            self._set_pdf(chosen[1], f"{Path(path).name} > {chosen[0]}")

        self._start(f"Mengekstrak {Path(path).name}...", task, done)

    def _choose(self, files):
        dialog = tk.Toplevel(self)
        dialog.title("Pilih PDF di dalam arsip")
        dialog.geometry(f"{self.px(560)}x{self.px(420)}")
        dialog.transient(self)
        chosen = []
        listbox = tk.Listbox(dialog, activestyle="none")
        for name, _path in files:
            listbox.insert("end", name)
        listbox.selection_set(0)

        def accept(_event=None):
            if listbox.curselection():
                chosen.append(files[listbox.curselection()[0]])
                dialog.destroy()

        buttons = tk.Frame(dialog)
        buttons.pack(side="bottom", fill="x", padx=8, pady=8)
        ttk.Button(buttons, text="Batal", command=dialog.destroy).pack(side="right")
        ttk.Button(buttons, text="Buka", command=accept).pack(side="right", padx=8)
        listbox.pack(fill="both", expand=True, padx=8, pady=(8, 0))
        listbox.bind("<Double-Button-1>", accept)
        dialog.bind("<Return>", accept)
        dialog.bind("<Escape>", lambda _e: dialog.destroy())
        listbox.focus_set()
        dialog.grab_set()
        self.wait_window(dialog)
        return chosen[0] if chosen else None

    def _set_pdf(self, path, label):
        self.pdf = Path(path)
        self.title(f"Pdf CAD {updater.VERSION} : {label}")
        self.page_number.set("1")
        self.total.config(text="")
        self.page_count = 0
        self.selection.set("")
        self.load_page()

    def load_page(self):
        if self.busy or not self.pdf:
            return
        try:
            number = int(self.page_number.get())
        except ValueError:
            number = 0
        pdf = self.pdf

        def task():
            page = pdfpage.render(pdf, number)
            return number, page, pdfpage.detect_area(page)

        self.page = self.photo = None
        self._place()
        self._start(f"Memuat halaman {number}...", task, self._show)

    def _show(self, result):
        self.shown, self.page, self.detected = result
        self.area = self.detected
        # Saat file baru dibuka, semua halaman terpilih.
        if not self.page_count:
            self.page_count = self.page.page_count
            self.selection.set(pdfpage.format_pages(range(1, self.page_count + 1)))
        self._sync_included()
        self.spin.config(to=self.page.page_count)
        self.total.config(text=f"dari {self.page.page_count}")
        self.status.set(f"Halaman {self.shown} siap. Seret di pratinjau untuk mengubah area.")
        self._place()

    # ---- pilihan halaman ----
    def _selected(self):
        return pdfpage.parse_pages(self.selection.get(), self.page_count)

    def _sync_included(self):
        try:
            self.included.set(self.shown in self._selected())
        except converter.ConvertError:
            self.included.set(False)

    def _toggle_included(self):
        if not self.page:
            return
        wanted = self.included.get()
        try:
            numbers = set(self._selected())
        except converter.ConvertError:
            numbers = set()
        numbers = numbers | {self.shown} if wanted else numbers - {self.shown}
        self.selection.set(pdfpage.format_pages(numbers))

    # ---- pratinjau dan area potong ----
    def _place(self):
        self.canvas.delete("all")
        width, height = self.canvas.winfo_width(), self.canvas.winfo_height()
        if not self.page:
            self.canvas.create_text(width // 2, height // 2, fill=MUTED, font=("Segoe UI Semibold", 14),
                                    text="Seret file PDF, ZIP, RAR, atau 7z ke sini")
            return
        image = self.page.image
        zoom = max(min((width - 16) / image.width, (height - 16) / image.height), 0.01)
        size = (max(int(image.width * zoom), 1), max(int(image.height * zoom), 1))
        self.photo = ImageTk.PhotoImage(image.resize(size, Image.Resampling.LANCZOS))
        self.offset = ((width - size[0]) // 2, (height - size[1]) // 2)
        self.canvas.create_image(*self.offset, anchor="nw", image=self.photo)
        self._draw_area()

    def reset_area(self):
        if self.detected:
            self.area = self.detected
            self._draw_area()

    def _rectangle(self, *corners):
        self.canvas.create_rectangle(*corners, outline=ORANGE, width=self.px(3), tags="area")

    def _draw_area(self):
        self.canvas.delete("area")
        if not (self.page and self.photo and self.crop_on.get()):
            return
        sx = self.photo.width() / self.page.width_mm
        sy = self.photo.height() / self.page.height_mm
        left, bottom = self.offset[0], self.offset[1] + self.photo.height()
        self._rectangle(left + self.area.left * sx, bottom - self.area.top * sy,
                        left + self.area.right * sx, bottom - self.area.bottom * sy)

    def _press(self, event):
        if self.page and self.crop_on.get() and not self.busy:
            self.drag = (event.x, event.y)

    def _move(self, event):
        if self.drag:
            self.canvas.delete("area")
            self._rectangle(*self.drag, event.x, event.y)

    def _release(self, event):
        if not self.drag:
            return
        (ax, ay), self.drag = self.drag, None
        # Klik tanpa seretan tidak mengubah area.
        if self.page and abs(event.x - ax) > 8 and abs(event.y - ay) > 8:
            def x_mm(x):
                return min(max((x - self.offset[0]) / self.photo.width(), 0), 1) * self.page.width_mm

            def y_mm(y):
                fraction = (self.offset[1] + self.photo.height() - y) / self.photo.height()
                return min(max(fraction, 0), 1) * self.page.height_mm

            self.area = converter.Area(x_mm(min(ax, event.x)), y_mm(max(ay, event.y)),
                                       x_mm(max(ax, event.x)), y_mm(min(ay, event.y)))
        self._draw_area()

    # ---- ekspor ----
    def _scale_value(self):
        try:
            value = float(self.scale.get().strip().replace(",", "."))
        except ValueError:
            value = 0
        if not 0.0001 <= value <= 1000000:
            messagebox.showwarning("Skala", "Faktor skala harus angka antara 0,0001 dan 1000000.")
            return None
        return value

    def _ask_target(self, title, suffix):
        kind = self.format.get()
        return filedialog.asksaveasfilename(
            title=title, defaultextension=f".{kind}", filetypes=[(kind.upper(), f"*.{kind}")],
            initialfile=f"{self.pdf.stem}_{suffix}.{kind}")

    def export_page(self):
        if self.busy or not self.page:
            self.status.set("Tampilkan satu halaman dulu.")
            return
        # Nomor yang baru diketik ditampilkan dulu, supaya yang diekspor sama dengan yang terlihat.
        if self.page_number.get().strip() != str(self.shown):
            self.load_page()
            return
        scale = self._scale_value()
        target = scale and self._ask_target("Simpan halaman ini", f"hal{self.shown}")
        if not target:
            return
        pdf = self.pdf
        page = converter.Page(self.shown, self.page.ink, self.area if self.crop_on.get() else None)
        self._start("Mengonversi dengan AutoCAD...",
                    lambda: converter.convert(pdf, page, target, scale),
                    lambda _r: self.status.set(f"Tersimpan: {target}"))

    def export_selected(self):
        """Halaman terpilih masuk satu file; tiap halaman memakai area deteksi otomatisnya."""
        if self.busy or not self.page:
            self.status.set("Buka PDF dulu.")
            return
        try:
            numbers = self._selected()
        except converter.ConvertError as error:
            messagebox.showwarning("Halaman", str(error))
            return
        scale = self._scale_value()
        suffix = "semua" if len(numbers) == self.page_count else f"{len(numbers)}hal"
        target = scale and self._ask_target("Simpan halaman terpilih ke satu file", suffix)
        if not target:
            return
        pdf, count, crop = self.pdf, len(numbers), self.crop_on.get()

        def task():
            pages = []
            for index, number in enumerate(numbers, 1):
                self._report(f"Membaca halaman {number} ({index} dari {count})...")
                page = pdfpage.render(pdf, number)
                pages.append(converter.Page(number, page.ink, pdfpage.detect_area(page) if crop else None))
            return converter.convert_merged(pdf, pages, target, scale, self._report)

        def done(failed):
            self.status.set(f"Tersimpan: {target} ({count - len(failed)} halaman)")
            if failed:
                messagebox.showwarning("Sebagian halaman tidak masuk", "\n".join(failed[:10]))

        self._start("Menyiapkan halaman...", task, done)

    # ---- pembaruan ----
    def check_update(self, manual):
        """manual=True: diminta lewat tombol, jadi hasil dan kegagalannya selalu diberitahukan."""
        if not manual:
            updater.remove_old_version()

        def work():
            try:
                result = updater.check(), None
            except Exception as error:
                # Saat dibuka tanpa internet, aplikasi tetap dipakai seperti biasa.
                result = None, error
            answers.put(result)

        def wait():
            if answers.empty():
                self.after(100, wait)
                return
            self._update_answer(*answers.get(), manual)

        answers = queue.Queue()
        threading.Thread(target=work, daemon=True).start()
        wait()

    def _update_answer(self, release, error, manual):
        if error or not release:
            if manual and error:
                messagebox.showwarning("Pembaruan", f"Tidak bisa memeriksa pembaruan: {error}")
            elif manual:
                messagebox.showinfo("Pembaruan", f"Anda sudah memakai versi terbaru ({updater.VERSION}).")
            return
        version, exe_url, hash_url = release
        if self.busy or not messagebox.askyesno("Pembaruan", f"Versi {version} tersedia. Pasang sekarang?"):
            return
        self._start("Mengunduh pembaruan...", lambda: updater.install(exe_url, hash_url),
                    lambda _r: self._quit())

    # ---- menutup ----
    def _drop_extracted(self):
        if self.extracted:
            shutil.rmtree(self.extracted, ignore_errors=True)
            self.extracted = None

    def _quit(self):
        self._drop_extracted()
        self.destroy()

    def _close(self):
        if self.busy and not messagebox.askyesno("Tutup", "Konversi masih berjalan. Tutup aplikasi?"):
            return
        self._quit()
