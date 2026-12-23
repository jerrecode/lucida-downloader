"""X11 drag source for the private desktop integration test."""
import gi,sys
gi.require_version('Gtk','3.0')
from gi.repository import Gtk,Gdk
win=Gtk.Window(title='Test source')
win.set_default_size(120,90)
win.move(0,0)
area=Gtk.EventBox()
area.add(Gtk.Label(label='Drag link'))
area.drag_source_set(Gdk.ModifierType.BUTTON1_MASK,[],Gdk.DragAction.COPY)
area.drag_source_add_text_targets()
area.drag_source_add_uri_targets()
def data(_,ctx,selection,info,time):
    print("sending",selection.get_target().name(),flush=True)
    if selection.get_target().name()=="text/uri-list": selection.set_uris([sys.argv[1]])
    else: selection.set_text(sys.argv[1],-1)
area.connect("drag-begin",lambda *_:print("drag started",flush=True))
area.connect("drag-end",lambda *_:print("drag ended",flush=True))
area.connect("drag-failed",lambda *a:print("failed",a[-1],flush=True))
area.connect('drag-data-get',data)
win.add(area)
win.show_all()
Gtk.main()
