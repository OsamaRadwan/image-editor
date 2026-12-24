"""Portable NVDA development module for an isolated Image Editor test desktop only.
Review named controls as NVDA UIA objects. No keystrokes, hooks or changes to reader settings.
"""
import ctypes
from ctypes import wintypes
import json
import os
from pathlib import Path
import re
import wx
import globalPluginHandler
import UIAHandler
import api
import speech
from NVDAObjects.UIA import UIA
from logHandler import log

class GlobalPlugin(globalPluginHandler.GlobalPlugin):
    def __init__(self):
        super().__init__()
        self.enabled=False
        desktop=os.environ.get('IE_DESK','')
        if not re.fullmatch('ImageEditorQA-[0-9a-f]{32}',desktop):return
        self.root=Path(os.environ['IE_WIN_REPORT'])/desktop
        # Resolve private function objects so the test never changes the
        # signatures of native APIs cached by the screen reader.
        user32=ctypes.WinDLL("user32", use_last_error=True)
        kernel32=ctypes.WinDLL("kernel32", use_last_error=True)
        thread=kernel32.GetCurrentThreadId
        thread.argtypes=[]
        thread.restype=wintypes.DWORD
        desktop_for=user32.GetThreadDesktop
        desktop_for.argtypes=[wintypes.DWORD]
        desktop_for.restype=wintypes.HANDLE
        name_for=user32.GetUserObjectInformationW
        name_for.argtypes=[wintypes.HANDLE,ctypes.c_int,ctypes.c_void_p,wintypes.DWORD,ctypes.POINTER(wintypes.DWORD)]
        name_for.restype=wintypes.BOOL
        self.window_owner=user32.GetWindowThreadProcessId
        self.window_owner.argtypes=[wintypes.HWND,ctypes.POINTER(wintypes.DWORD)]
        self.window_owner.restype=wintypes.DWORD
        current=ctypes.create_unicode_buffer(120)
        count=wintypes.DWORD()
        handle=desktop_for(thread())
        if not handle or not name_for(handle,2,current,ctypes.sizeof(current),ctypes.byref(count)):return
        if current.value!=desktop:return
        self.enabled=True
        self.last=''
        self.ready=False
        wx.CallLater(300,self.read)
    def read(self):
        if not self.enabled:return
        try:
            # The constructor can run before the message loop or UIA client
            # is available. Signal readiness only from a live reader callback.
            if not self.ready:
                if not getattr(UIAHandler.handler,'clientObject',None):return
                (self.root/'review-ready').write_text('ready')
                self.ready=True
            request=self.root/'review-request'
            if not request.exists():return
            text=request.read_text(encoding='utf-8-sig')
            if not text or text==self.last:return
            details=json.loads(text)
            window=int(details['window'])
            pid=int(details['pid'])
            owner=wintypes.DWORD()
            if not self.window_owner(window,ctypes.byref(owner)):return
            if not pid or owner.value!=pid: return
            handler=UIAHandler.handler
            client=handler.clientObject
            root=client.ElementFromHandleBuildCache(window,handler.baseCacheRequest)
            if root.currentProcessId!=pid:return
            condition=client.CreatePropertyCondition(30005,details['name'])
            kind={'Brightness':50015,'File path':50004,'Enter file paths directly':50002}.get(details['name'])
            if kind:
                control=client.CreatePropertyCondition(30003,kind)
                condition=client.CreateAndCondition(condition,control)
            element=root.FindFirstBuildCache(4,condition,handler.baseCacheRequest)
            if not element or element.currentProcessId!=pid:return
            obj=UIA(UIAElement=element)
            if obj.processID!=pid or not obj.name:return
            if api.setNavigatorObject(obj):
                speech.speakObject(api.getNavigatorObject())
                log.info("Editor navigator read '%s' role %s",obj.name,obj.role)
                self.last=text
                (self.root/'review-response').write_text(str(details['number']),encoding='ascii')
        except Exception as error:
            # UIA can time out while a shell picker returns the owner. Reacquire
            # the object on the next callback. Keep the original test deadline
            # and only acknowledge requests after actual reader output.
            if getattr(error, "hresult", None) == -2146233083:
                log.warning("Temporary UI Automation timeout in the private reader")
                return
            log.exception("Isolated Image Editor review failed")
            self.last=text if 'text' in locals() else ''
        finally:
            if self.enabled:wx.CallLater(230,self.read)
    def terminate(self):
        self.enabled=False
        super().terminate()
