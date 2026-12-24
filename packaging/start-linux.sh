#!/bin/sh
# Set the glibc policy before the runtime starts any worker threads. Large
# image buffers can then be unmapped when freed after a preview or export.
# An explicit allocator policy inherited from the desktop takes precedence.
set -eu
case ":${GLIBC_TUNABLES-}:" in
    *:glibc.malloc.mmap_threshold=*:*) ;;
    *)
        if [ "${MALLOC_MMAP_THRESHOLD_+set}" != set ]; then
            export MALLOC_MMAP_THRESHOLD_=262144
        fi
        ;;
esac

# Preserve the caller's working directory for relative file arguments.
# Resolve a launcher symlink without treating a document name as an option.
launcher=$(readlink -f -- "$0") || exit 126
exec "$launcher.bin" "$@"
