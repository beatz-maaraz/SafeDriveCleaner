use rayon::prelude::*;
use sha2::{Digest, Sha256};
use std::ffi::{CStr, OsString};
use std::fs::File;
use std::io::Read;
use std::os::windows::ffi::{OsStrExt, OsStringExt};
use std::path::{Path, PathBuf};
use std::ptr;
use std::slice;

const FILE_ATTRIBUTE_DIRECTORY: u32 = 0x0010;
const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x0400;
const FIND_EX_INFO_BASIC: u32 = 1;
const FIND_EX_SEARCH_NAME_MATCH: u32 = 0;
const FIND_FIRST_EX_LARGE_FETCH: u32 = 2;
const INVALID_HANDLE_VALUE: isize = -1;
const HEX_UPPER: &[u8; 16] = b"0123456789ABCDEF";

#[repr(C)]
#[derive(Clone, Copy)]
struct FileTime {
    dw_low_date_time: u32,
    dw_high_date_time: u32,
}

#[repr(C)]
struct Win32FindDataW {
    dw_file_attributes: u32,
    ft_creation_time: FileTime,
    ft_last_access_time: FileTime,
    ft_last_write_time: FileTime,
    n_file_size_high: u32,
    n_file_size_low: u32,
    dw_reserved0: u32,
    dw_reserved1: u32,
    c_file_name: [u16; 260],
    c_alternate_file_name: [u16; 14],
}

#[link(name = "kernel32")]
extern "system" {
    fn FindFirstFileExW(
        lp_file_name: *const u16,
        f_info_level_id: u32,
        lp_find_file_data: *mut Win32FindDataW,
        f_search_op: u32,
        lp_search_filter: *const u8,
        dw_additional_flags: u32,
    ) -> isize;
    fn FindNextFileW(h_find_file: isize, lp_find_file_data: *mut Win32FindDataW) -> i32;
    fn FindClose(h_find_file: isize) -> i32;
    fn GetFileAttributesW(lp_file_name: *const u16) -> u32;
    fn GetCurrentProcess() -> isize;
    fn SetProcessWorkingSetSizeEx(
        h_process: isize,
        dw_minimum_working_set_size: usize,
        dw_maximum_working_set_size: usize,
        flags: u32,
    ) -> i32;
}

fn utf16_ptr_to_pathbuf(ptr: *const u16) -> Option<PathBuf> {
    if ptr.is_null() {
        return None;
    }
    let mut len = 0usize;
    unsafe {
        while *ptr.add(len) != 0 {
            len += 1;
        }
        let wide = slice::from_raw_parts(ptr, len);
        Some(PathBuf::from(OsString::from_wide(wide)))
    }
}

fn encode_hex_upper(bytes: &[u8]) -> String {
    let mut out = String::with_capacity(bytes.len() * 2);
    for &b in bytes {
        out.push(HEX_UPPER[(b >> 4) as usize] as char);
        out.push(HEX_UPPER[(b & 0x0F) as usize] as char);
    }
    out
}

#[inline]
fn filetime_to_i64(ft: FileTime) -> i64 {
    ((ft.dw_high_date_time as i64) << 32) | (ft.dw_low_date_time as i64)
}

#[inline]
fn is_dot_or_dotdot(name: &[u16; 260]) -> bool {
    name[0] == b'.' as u16 && (name[1] == 0 || (name[1] == b'.' as u16 && name[2] == 0))
}

fn wide_name_len(name: &[u16; 260]) -> usize {
    let mut i = 0;
    while i < name.len() && name[i] != 0 {
        i += 1;
    }
    i
}

/// Fast zero-GC NTFS directory walker using Win32 `FindFirstFileExW` (`FindExInfoBasic` + `FIND_FIRST_EX_LARGE_FETCH`).
/// Reads file size, attributes, and timestamp directly from the kernel find buffer with zero per-file opens.
pub fn measure_path_rust(root: &Path) -> (u64, u32, i64) {
    let mut wide_root: Vec<u16> = root.as_os_str().encode_wide().collect();
    while wide_root.last() == Some(&(b'\\' as u16)) && wide_root.len() > 3 {
        wide_root.pop();
    }
    wide_root.push(0);

    let root_attrs = unsafe { GetFileAttributesW(wide_root.as_ptr()) };
    if root_attrs == u32::MAX || (root_attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0 {
        return (0, 0, 0);
    }

    if (root_attrs & FILE_ATTRIBUTE_DIRECTORY) == 0 {
        let mut find_data: Win32FindDataW = unsafe { std::mem::zeroed() };
        let h = unsafe {
            FindFirstFileExW(
                wide_root.as_ptr(),
                FIND_EX_INFO_BASIC,
                &mut find_data,
                FIND_EX_SEARCH_NAME_MATCH,
                ptr::null(),
                0,
            )
        };
        if h == INVALID_HANDLE_VALUE {
            return (0, 0, 0);
        }
        unsafe { FindClose(h) };
        let size = ((find_data.n_file_size_high as u64) << 32) | (find_data.n_file_size_low as u64);
        return (size, 1, filetime_to_i64(find_data.ft_last_write_time));
    }

    wide_root.pop(); // remove null terminator

    let mut total_bytes: u64 = 0;
    let mut file_count: u32 = 0;
    let mut latest_ft: i64 = 0;

    let mut stack: Vec<Vec<u16>> = Vec::with_capacity(64);
    stack.push(wide_root);

    let mut find_data: Win32FindDataW = unsafe { std::mem::zeroed() };
    let mut pattern: Vec<u16> = Vec::with_capacity(300);

    while let Some(dir_wide) = stack.pop() {
        pattern.clear();
        pattern.extend_from_slice(&dir_wide);
        if pattern.last() != Some(&(b'\\' as u16)) {
            pattern.push(b'\\' as u16);
        }
        pattern.push(b'*' as u16);
        pattern.push(0);

        let handle = unsafe {
            FindFirstFileExW(
                pattern.as_ptr(),
                FIND_EX_INFO_BASIC,
                &mut find_data,
                FIND_EX_SEARCH_NAME_MATCH,
                ptr::null(),
                FIND_FIRST_EX_LARGE_FETCH,
            )
        };

        if handle == INVALID_HANDLE_VALUE {
            continue;
        }

        loop {
            if !is_dot_or_dotdot(&find_data.c_file_name) {
                let attrs = find_data.dw_file_attributes;
                if (attrs & FILE_ATTRIBUTE_REPARSE_POINT) == 0 {
                    if (attrs & FILE_ATTRIBUTE_DIRECTORY) != 0 {
                        let name_len = wide_name_len(&find_data.c_file_name);
                        let mut child = Vec::with_capacity(dir_wide.len() + 1 + name_len);
                        child.extend_from_slice(&dir_wide);
                        if child.last() != Some(&(b'\\' as u16)) {
                            child.push(b'\\' as u16);
                        }
                        child.extend_from_slice(&find_data.c_file_name[..name_len]);
                        stack.push(child);
                    } else {
                        let size = ((find_data.n_file_size_high as u64) << 32)
                            | (find_data.n_file_size_low as u64);
                        total_bytes = total_bytes.saturating_add(size);
                        file_count = file_count.saturating_add(1);
                        let ft = filetime_to_i64(find_data.ft_last_write_time);
                        if ft > latest_ft {
                            latest_ft = ft;
                        }
                    }
                }
            }

            if unsafe { FindNextFileW(handle, &mut find_data) } == 0 {
                break;
            }
        }

        unsafe { FindClose(handle) };
    }

    (total_bytes, file_count, latest_ft)
}

pub fn sha256_file_rust(path: &Path) -> Option<String> {
    let mut file = File::open(path).ok()?;
    let mut hasher = Sha256::new();
    let mut buf = vec![0u8; 131_072]; // 128 KB stack-friendly heap buffer
    loop {
        let n = file.read(&mut buf).ok()?;
        if n == 0 {
            break;
        }
        hasher.update(&buf[..n]);
    }
    let digest = hasher.finalize();
    Some(encode_hex_upper(&digest))
}

#[no_mangle]
pub extern "C" fn safedrive_engine_info(out_buf: *mut u8, out_cap: usize) -> i32 {
    const INFO: &[u8] = b"safedrive_core 0.2.0 (Rust Win32 NTFS, RAM Trim & Parallel SHA-256)";
    if out_buf.is_null() || out_cap == 0 {
        return -1;
    }
    let n = INFO.len().min(out_cap.saturating_sub(1));
    unsafe {
        ptr::copy_nonoverlapping(INFO.as_ptr(), out_buf, n);
        *out_buf.add(n) = 0;
    }
    n as i32
}

#[no_mangle]
pub extern "C" fn safedrive_measure_path(
    path_utf16: *const u16,
    out_bytes: *mut u64,
    out_files: *mut u32,
    out_latest_filetime: *mut i64,
) -> i32 {
    let Some(path) = utf16_ptr_to_pathbuf(path_utf16) else {
        return -1;
    };
    let (bytes, files, ft) = measure_path_rust(&path);
    unsafe {
        if !out_bytes.is_null() {
            *out_bytes = bytes;
        }
        if !out_files.is_null() {
            *out_files = files;
        }
        if !out_latest_filetime.is_null() {
            *out_latest_filetime = ft;
        }
    }
    0
}

#[no_mangle]
pub extern "C" fn safedrive_trim_working_set() -> i32 {
    let ok = unsafe { SetProcessWorkingSetSizeEx(GetCurrentProcess(), usize::MAX, usize::MAX, 0) };
    if ok != 0 { 0 } else { -1 }
}

#[no_mangle]
pub extern "C" fn safedrive_sha256_file(
    path_utf16: *const u16,
    out_hex: *mut u8,
    out_cap: usize,
) -> i32 {
    if out_hex.is_null() || out_cap < 65 {
        return -1;
    }
    let Some(path) = utf16_ptr_to_pathbuf(path_utf16) else {
        return -1;
    };
    let Some(hex) = sha256_file_rust(&path) else {
        return -2;
    };
    let bytes = hex.as_bytes();
    unsafe {
        ptr::copy_nonoverlapping(bytes.as_ptr(), out_hex, 64);
        *out_hex.add(64) = 0;
    }
    0
}

/// Computes SHA-256 hashes in parallel across all CPU cores for newline-separated UTF-8 paths.
/// Writes lines formatted as `HEX|path\n` into a Rust-allocated buffer freed via `safedrive_free_buffer`.
#[no_mangle]
pub extern "C" fn safedrive_hash_paths_parallel(
    paths_utf8_newline: *const i8,
    out_ptr: *mut *mut u8,
    out_len: *mut usize,
) -> i32 {
    if paths_utf8_newline.is_null() || out_ptr.is_null() || out_len.is_null() {
        return -1;
    }

    let c_str = unsafe { CStr::from_ptr(paths_utf8_newline) };
    let Ok(input) = c_str.to_str() else {
        return -1;
    };

    let paths: Vec<&str> = input
        .lines()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .collect();

    let hashed: Vec<String> = paths
        .par_iter()
        .filter_map(|p| {
            let hash = sha256_file_rust(Path::new(p))?;
            Some(format!("{hash}|{p}\n"))
        })
        .collect();

    let mut joined = String::with_capacity(hashed.iter().map(|s| s.len()).sum());
    for line in hashed {
        joined.push_str(&line);
    }

    let mut bytes = joined.into_bytes();
    let len = bytes.len();
    bytes.shrink_to_fit();
    let ptr = bytes.as_mut_ptr();
    std::mem::forget(bytes);

    unsafe {
        *out_ptr = ptr;
        *out_len = len;
    }
    0
}

#[no_mangle]
pub extern "C" fn safedrive_free_buffer(ptr: *mut u8, len: usize) {
    if ptr.is_null() {
        return;
    }
    unsafe {
        let _ = Vec::from_raw_parts(ptr, len, len);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::fs;

    #[test]
    fn measure_and_hash_temp_files() {
        let dir = std::env::temp_dir().join("sdc_rust_unit_test_v2");
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(dir.join("sub")).unwrap();
        let f1 = dir.join("a.bin");
        let f2 = dir.join("sub").join("b.bin");
        fs::write(&f1, b"hello rust").unwrap();
        fs::write(&f2, b"12345").unwrap();

        let (bytes, files, ft) = measure_path_rust(&dir);
        assert_eq!(bytes, 15);
        assert_eq!(files, 2);
        assert!(ft > 0);

        let hash = sha256_file_rust(&f1).unwrap();
        assert_eq!(hash.len(), 64);
        assert_eq!(safedrive_trim_working_set(), 0);

        let _ = fs::remove_dir_all(&dir);
    }
}
