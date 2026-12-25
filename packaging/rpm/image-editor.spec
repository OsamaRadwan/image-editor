# Package the already published, self-contained Linux binaries without modifying them.
# RPM reference: https://rpm.org/docs/latest/manual/spec.html
%global app_id io.github.OsamaRadwan.ImageEditor
%global debug_package %{nil}
%global _build_id_links none
%global __os_install_post %{nil}
%global _binary_payload w6.xzdio
%global _binary_filedigest_algorithm 8
%global use_source_date_epoch_as_buildtime 1
%global clamp_mtime_to_source_date_epoch 1

Name:           image-editor
Version:        1.0.0
Release:        1
Summary:        Offline photo editor with reversible edits and bilingual text
License:        LicenseRef-Image-Editor
URL:            https://github.com/OsamaRadwan/image-editor
Source0:        https://github.com/OsamaRadwan/image-editor/releases/download/v%{version}/ImageEditor-%{version}-linux-x64.tar.gz
Source1:        image-editor.desktop
Source2:        image-editor.xml
Source3:        README.rpm
Source4:        SHA256SUMS.txt
ExclusiveArch:  x86_64
BuildRequires:  desktop-file-utils
BuildRequires:  tar
BuildRequires:  gzip
BuildRequires:  coreutils

# Private .NET assemblies and native libraries are part of this app alone.
# Declare the host APIs explicitly instead of exporting the bundled libraries.
AutoReqProv:    no
Requires:       /bin/sh, /usr/bin/readlink
Requires:       libc.so.6(GLIBC_2.34)(64bit), libgcc_s.so.1()(64bit), libstdc++.so.6()(64bit)
Requires:       libcrypto.so.3()(64bit), libssl.so.3()(64bit), libicu, libz.so.1()(64bit)
Requires:       libfontconfig.so.1()(64bit), libfreetype.so.6()(64bit)
Requires:       libX11.so.6()(64bit), libX11-xcb.so.1()(64bit), libxcb.so.1()(64bit)
Requires:       libXext.so.6()(64bit), libXrender.so.1()(64bit), libXrandr.so.2()(64bit)
Requires:       libXi.so.6()(64bit), libXcursor.so.1()(64bit), libXfixes.so.3()(64bit)
Requires:       libICE.so.6()(64bit), libSM.so.6()(64bit)
Requires:       libxkbcommon.so.0()(64bit), libxkbcommon-x11.so.0()(64bit)
Requires:       libGL.so.1()(64bit), libEGL.so.1()(64bit), libgtk-3.so.0()(64bit)
Requires:       /usr/bin/gio, /usr/bin/xdg-open, /usr/bin/dbus-run-session
Requires:       desktop-file-utils, shared-mime-info, hicolor-icon-theme
Requires(postun): /usr/bin/update-desktop-database
Recommends:     /usr/bin/Xwayland, dejavu-sans-fonts

%description
Crop, adjust and annotate still images. Save editable projects or export
JPEG, PNG and WebP images. English and Arabic interfaces, annotation fonts
and the .NET runtime are included. Use X11 or Wayland with XWayland enabled.

%prep
(cd "%{_sourcedir}" && sha256sum -c SHA256SUMS.txt)
%setup -q -n ImageEditor

%build
# No rebuild or binary stripping. All application bytes must match Source0.

%install
appdir="%{buildroot}%{_libdir}/%{name}"
install -d -m 0755 "$appdir" "%{buildroot}%{_bindir}"
cp -a . "$appdir/"
ln -s ../lib64/%{name}/ImageEditor "%{buildroot}%{_bindir}/%{name}"
install -Dpm 0644 "%{SOURCE1}" "%{buildroot}%{_datadir}/applications/%{app_id}.desktop"
install -Dpm 0644 "%{SOURCE2}" "%{buildroot}%{_datadir}/mime/packages/%{app_id}.xml"
install -Dpm 0644 ImageEditor.png "%{buildroot}%{_datadir}/icons/hicolor/256x256/apps/%{app_id}.png"
install -Dpm 0644 "%{SOURCE3}" "%{buildroot}%{_docdir}/%{name}/README.rpm"

%check
test -x "%{buildroot}%{_bindir}/%{name}"
test -x "%{buildroot}%{_libdir}/%{name}/ImageEditor.bin"
desktop-file-validate "%{buildroot}%{_datadir}/applications/%{app_id}.desktop"

# On a minimal system DNF can also remove desktop-file-utils in this
# transaction. Its end-of-transaction trigger then cannot clear the old entry.
%postun
if [ "$1" -eq 0 ]; then
    /usr/bin/update-desktop-database -q /usr/share/applications || :
fi

%files
%defattr(-,root,root,-)
%{_bindir}/%{name}
%{_libdir}/%{name}
%{_datadir}/applications/%{app_id}.desktop
%{_datadir}/mime/packages/%{app_id}.xml
%{_datadir}/icons/hicolor/256x256/apps/%{app_id}.png
%doc %{_docdir}/%{name}
