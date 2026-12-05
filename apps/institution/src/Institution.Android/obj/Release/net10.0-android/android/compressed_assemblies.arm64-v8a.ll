; ModuleID = 'compressed_assemblies.arm64-v8a.ll'
source_filename = "compressed_assemblies.arm64-v8a.ll"
target datalayout = "e-m:e-i8:8:32-i16:16:32-i64:64-i128:128-n32:64-S128"
target triple = "aarch64-unknown-linux-android21"

%struct.CompressedAssemblyDescriptor = type {
	i32, ; uint32_t uncompressed_file_size
	i1, ; bool loaded
	i32 ; uint32_t buffer_offset
}

@compressed_assembly_count = dso_local local_unnamed_addr constant i32 179, align 4

@compressed_assembly_descriptors = dso_local local_unnamed_addr global [179 x %struct.CompressedAssemblyDescriptor] [
	%struct.CompressedAssemblyDescriptor {
		i32 230400, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 0; uint32_t buffer_offset
	}, ; 0: Institution.Android
	%struct.CompressedAssemblyDescriptor {
		i32 3584, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 230400; uint32_t buffer_offset
	}, ; 1: _Microsoft.Android.Resource.Designer
	%struct.CompressedAssemblyDescriptor {
		i32 311592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 233984; uint32_t buffer_offset
	}, ; 2: Microsoft.CSharp
	%struct.CompressedAssemblyDescriptor {
		i32 428880, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 545576; uint32_t buffer_offset
	}, ; 3: Microsoft.VisualBasic.Core
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 974456; uint32_t buffer_offset
	}, ; 4: Microsoft.VisualBasic
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 991648; uint32_t buffer_offset
	}, ; 5: Microsoft.Win32.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 33064, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1007344; uint32_t buffer_offset
	}, ; 6: Microsoft.Win32.Registry
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1040408; uint32_t buffer_offset
	}, ; 7: System.AppContext
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1055592; uint32_t buffer_offset
	}, ; 8: System.Buffers
	%struct.CompressedAssemblyDescriptor {
		i32 88872, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1070736; uint32_t buffer_offset
	}, ; 9: System.Collections.Concurrent
	%struct.CompressedAssemblyDescriptor {
		i32 251176, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1159608; uint32_t buffer_offset
	}, ; 10: System.Collections.Immutable
	%struct.CompressedAssemblyDescriptor {
		i32 47912, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1410784; uint32_t buffer_offset
	}, ; 11: System.Collections.NonGeneric
	%struct.CompressedAssemblyDescriptor {
		i32 47952, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1458696; uint32_t buffer_offset
	}, ; 12: System.Collections.Specialized
	%struct.CompressedAssemblyDescriptor {
		i32 112936, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1506648; uint32_t buffer_offset
	}, ; 13: System.Collections
	%struct.CompressedAssemblyDescriptor {
		i32 102736, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1619584; uint32_t buffer_offset
	}, ; 14: System.ComponentModel.Annotations
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1722320; uint32_t buffer_offset
	}, ; 15: System.ComponentModel.DataAnnotations
	%struct.CompressedAssemblyDescriptor {
		i32 26408, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1739000; uint32_t buffer_offset
	}, ; 16: System.ComponentModel.EventBasedAsync
	%struct.CompressedAssemblyDescriptor {
		i32 42280, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1765408; uint32_t buffer_offset
	}, ; 17: System.ComponentModel.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 316712, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1807688; uint32_t buffer_offset
	}, ; 18: System.ComponentModel.TypeConverter
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2124400; uint32_t buffer_offset
	}, ; 19: System.ComponentModel
	%struct.CompressedAssemblyDescriptor {
		i32 19240, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2140568; uint32_t buffer_offset
	}, ; 20: System.Configuration
	%struct.CompressedAssemblyDescriptor {
		i32 50472, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2159808; uint32_t buffer_offset
	}, ; 21: System.Console
	%struct.CompressedAssemblyDescriptor {
		i32 23376, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2210280; uint32_t buffer_offset
	}, ; 22: System.Core
	%struct.CompressedAssemblyDescriptor {
		i32 1018152, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2233656; uint32_t buffer_offset
	}, ; 23: System.Data.Common
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3251808; uint32_t buffer_offset
	}, ; 24: System.Data.DataSetExtensions
	%struct.CompressedAssemblyDescriptor {
		i32 25424, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3267464; uint32_t buffer_offset
	}, ; 25: System.Data
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3292888; uint32_t buffer_offset
	}, ; 26: System.Diagnostics.Contracts
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3309056; uint32_t buffer_offset
	}, ; 27: System.Diagnostics.Debug
	%struct.CompressedAssemblyDescriptor {
		i32 202576, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3324712; uint32_t buffer_offset
	}, ; 28: System.Diagnostics.DiagnosticSource
	%struct.CompressedAssemblyDescriptor {
		i32 29520, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3527288; uint32_t buffer_offset
	}, ; 29: System.Diagnostics.FileVersionInfo
	%struct.CompressedAssemblyDescriptor {
		i32 129360, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3556808; uint32_t buffer_offset
	}, ; 30: System.Diagnostics.Process
	%struct.CompressedAssemblyDescriptor {
		i32 25896, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3686168; uint32_t buffer_offset
	}, ; 31: System.Diagnostics.StackTrace
	%struct.CompressedAssemblyDescriptor {
		i32 31528, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3712064; uint32_t buffer_offset
	}, ; 32: System.Diagnostics.TextWriterTraceListener
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3743592; uint32_t buffer_offset
	}, ; 33: System.Diagnostics.Tools
	%struct.CompressedAssemblyDescriptor {
		i32 58664, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3758736; uint32_t buffer_offset
	}, ; 34: System.Diagnostics.TraceSource
	%struct.CompressedAssemblyDescriptor {
		i32 16208, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3817400; uint32_t buffer_offset
	}, ; 35: System.Diagnostics.Tracing
	%struct.CompressedAssemblyDescriptor {
		i32 64808, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3833608; uint32_t buffer_offset
	}, ; 36: System.Drawing.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 20264, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3898416; uint32_t buffer_offset
	}, ; 37: System.Drawing
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3918680; uint32_t buffer_offset
	}, ; 38: System.Dynamic.Runtime
	%struct.CompressedAssemblyDescriptor {
		i32 97104, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3934848; uint32_t buffer_offset
	}, ; 39: System.Formats.Asn1
	%struct.CompressedAssemblyDescriptor {
		i32 127312, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4031952; uint32_t buffer_offset
	}, ; 40: System.Formats.Tar
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4159264; uint32_t buffer_offset
	}, ; 41: System.Globalization.Calendars
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4174920; uint32_t buffer_offset
	}, ; 42: System.Globalization.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4190064; uint32_t buffer_offset
	}, ; 43: System.Globalization
	%struct.CompressedAssemblyDescriptor {
		i32 41256, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4205720; uint32_t buffer_offset
	}, ; 44: System.IO.Compression.Brotli
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4246976; uint32_t buffer_offset
	}, ; 45: System.IO.Compression.FileSystem
	%struct.CompressedAssemblyDescriptor {
		i32 53544, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4262120; uint32_t buffer_offset
	}, ; 46: System.IO.Compression.ZipFile
	%struct.CompressedAssemblyDescriptor {
		i32 167760, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4315664; uint32_t buffer_offset
	}, ; 47: System.IO.Compression
	%struct.CompressedAssemblyDescriptor {
		i32 32080, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4483424; uint32_t buffer_offset
	}, ; 48: System.IO.FileSystem.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 51496, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4515504; uint32_t buffer_offset
	}, ; 49: System.IO.FileSystem.DriveInfo
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4567000; uint32_t buffer_offset
	}, ; 50: System.IO.FileSystem.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 55120, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4582144; uint32_t buffer_offset
	}, ; 51: System.IO.FileSystem.Watcher
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4637264; uint32_t buffer_offset
	}, ; 52: System.IO.FileSystem
	%struct.CompressedAssemblyDescriptor {
		i32 43304, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4652960; uint32_t buffer_offset
	}, ; 53: System.IO.IsolatedStorage
	%struct.CompressedAssemblyDescriptor {
		i32 50000, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4696264; uint32_t buffer_offset
	}, ; 54: System.IO.MemoryMappedFiles
	%struct.CompressedAssemblyDescriptor {
		i32 78120, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4746264; uint32_t buffer_offset
	}, ; 55: System.IO.Pipelines
	%struct.CompressedAssemblyDescriptor {
		i32 23336, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4824384; uint32_t buffer_offset
	}, ; 56: System.IO.Pipes.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 67408, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4847720; uint32_t buffer_offset
	}, ; 57: System.IO.Pipes
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4915128; uint32_t buffer_offset
	}, ; 58: System.IO.UnmanagedMemoryStream
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4930784; uint32_t buffer_offset
	}, ; 59: System.IO
	%struct.CompressedAssemblyDescriptor {
		i32 456488, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4946440; uint32_t buffer_offset
	}, ; 60: System.Linq.AsyncEnumerable
	%struct.CompressedAssemblyDescriptor {
		i32 575272, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 5402928; uint32_t buffer_offset
	}, ; 61: System.Linq.Expressions
	%struct.CompressedAssemblyDescriptor {
		i32 223016, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 5978200; uint32_t buffer_offset
	}, ; 62: System.Linq.Parallel
	%struct.CompressedAssemblyDescriptor {
		i32 78672, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6201216; uint32_t buffer_offset
	}, ; 63: System.Linq.Queryable
	%struct.CompressedAssemblyDescriptor {
		i32 201000, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6279888; uint32_t buffer_offset
	}, ; 64: System.Linq
	%struct.CompressedAssemblyDescriptor {
		i32 55592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6480888; uint32_t buffer_offset
	}, ; 65: System.Memory
	%struct.CompressedAssemblyDescriptor {
		i32 56144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6536480; uint32_t buffer_offset
	}, ; 66: System.Net.Http.Json
	%struct.CompressedAssemblyDescriptor {
		i32 681256, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6592624; uint32_t buffer_offset
	}, ; 67: System.Net.Http
	%struct.CompressedAssemblyDescriptor {
		i32 132904, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7273880; uint32_t buffer_offset
	}, ; 68: System.Net.HttpListener
	%struct.CompressedAssemblyDescriptor {
		i32 175952, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7406784; uint32_t buffer_offset
	}, ; 69: System.Net.Mail
	%struct.CompressedAssemblyDescriptor {
		i32 52560, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7582736; uint32_t buffer_offset
	}, ; 70: System.Net.NameResolution
	%struct.CompressedAssemblyDescriptor {
		i32 66384, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7635296; uint32_t buffer_offset
	}, ; 71: System.Net.NetworkInformation
	%struct.CompressedAssemblyDescriptor {
		i32 55592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7701680; uint32_t buffer_offset
	}, ; 72: System.Net.Ping
	%struct.CompressedAssemblyDescriptor {
		i32 108840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7757272; uint32_t buffer_offset
	}, ; 73: System.Net.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 171816, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7866112; uint32_t buffer_offset
	}, ; 74: System.Net.Quic
	%struct.CompressedAssemblyDescriptor {
		i32 161576, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8037928; uint32_t buffer_offset
	}, ; 75: System.Net.Requests
	%struct.CompressedAssemblyDescriptor {
		i32 255784, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8199504; uint32_t buffer_offset
	}, ; 76: System.Net.Security
	%struct.CompressedAssemblyDescriptor {
		i32 40784, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8455288; uint32_t buffer_offset
	}, ; 77: System.Net.ServerSentEvents
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8496072; uint32_t buffer_offset
	}, ; 78: System.Net.ServicePoint
	%struct.CompressedAssemblyDescriptor {
		i32 238416, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8511216; uint32_t buffer_offset
	}, ; 79: System.Net.Sockets
	%struct.CompressedAssemblyDescriptor {
		i32 70440, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8749632; uint32_t buffer_offset
	}, ; 80: System.Net.WebClient
	%struct.CompressedAssemblyDescriptor {
		i32 33064, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8820072; uint32_t buffer_offset
	}, ; 81: System.Net.WebHeaderCollection
	%struct.CompressedAssemblyDescriptor {
		i32 23336, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8853136; uint32_t buffer_offset
	}, ; 82: System.Net.WebProxy
	%struct.CompressedAssemblyDescriptor {
		i32 51496, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8876472; uint32_t buffer_offset
	}, ; 83: System.Net.WebSockets.Client
	%struct.CompressedAssemblyDescriptor {
		i32 109352, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8927968; uint32_t buffer_offset
	}, ; 84: System.Net.WebSockets
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9037320; uint32_t buffer_offset
	}, ; 85: System.Net
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9054512; uint32_t buffer_offset
	}, ; 86: System.Numerics.Vectors
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9070208; uint32_t buffer_offset
	}, ; 87: System.Numerics
	%struct.CompressedAssemblyDescriptor {
		i32 41296, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9085352; uint32_t buffer_offset
	}, ; 88: System.ObjectModel
	%struct.CompressedAssemblyDescriptor {
		i32 859432, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9126648; uint32_t buffer_offset
	}, ; 89: System.Private.DataContractSerialization
	%struct.CompressedAssemblyDescriptor {
		i32 105768, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9986080; uint32_t buffer_offset
	}, ; 90: System.Private.Uri
	%struct.CompressedAssemblyDescriptor {
		i32 153896, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 10091848; uint32_t buffer_offset
	}, ; 91: System.Private.Xml.Linq
	%struct.CompressedAssemblyDescriptor {
		i32 3107152, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 10245744; uint32_t buffer_offset
	}, ; 92: System.Private.Xml
	%struct.CompressedAssemblyDescriptor {
		i32 38184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13352896; uint32_t buffer_offset
	}, ; 93: System.Reflection.DispatchProxy
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13391080; uint32_t buffer_offset
	}, ; 94: System.Reflection.Emit.ILGeneration
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13406736; uint32_t buffer_offset
	}, ; 95: System.Reflection.Emit.Lightweight
	%struct.CompressedAssemblyDescriptor {
		i32 133416, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13422392; uint32_t buffer_offset
	}, ; 96: System.Reflection.Emit
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13555808; uint32_t buffer_offset
	}, ; 97: System.Reflection.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 503592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13570952; uint32_t buffer_offset
	}, ; 98: System.Reflection.Metadata
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14074544; uint32_t buffer_offset
	}, ; 99: System.Reflection.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 24400, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14090200; uint32_t buffer_offset
	}, ; 100: System.Reflection.TypeExtensions
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14114600; uint32_t buffer_offset
	}, ; 101: System.Reflection
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14130768; uint32_t buffer_offset
	}, ; 102: System.Resources.Reader
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14145952; uint32_t buffer_offset
	}, ; 103: System.Resources.ResourceManager
	%struct.CompressedAssemblyDescriptor {
		i32 26920, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14161608; uint32_t buffer_offset
	}, ; 104: System.Resources.Writer
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14188528; uint32_t buffer_offset
	}, ; 105: System.Runtime.CompilerServices.Unsafe
	%struct.CompressedAssemblyDescriptor {
		i32 17232, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14203672; uint32_t buffer_offset
	}, ; 106: System.Runtime.CompilerServices.VisualC
	%struct.CompressedAssemblyDescriptor {
		i32 17704, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14220904; uint32_t buffer_offset
	}, ; 107: System.Runtime.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14238608; uint32_t buffer_offset
	}, ; 108: System.Runtime.Handles
	%struct.CompressedAssemblyDescriptor {
		i32 38184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14254264; uint32_t buffer_offset
	}, ; 109: System.Runtime.InteropServices.JavaScript
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14292448; uint32_t buffer_offset
	}, ; 110: System.Runtime.InteropServices.RuntimeInformation
	%struct.CompressedAssemblyDescriptor {
		i32 64848, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14308104; uint32_t buffer_offset
	}, ; 111: System.Runtime.InteropServices
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14372952; uint32_t buffer_offset
	}, ; 112: System.Runtime.Intrinsics
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14390144; uint32_t buffer_offset
	}, ; 113: System.Runtime.Loader
	%struct.CompressedAssemblyDescriptor {
		i32 145192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14405800; uint32_t buffer_offset
	}, ; 114: System.Runtime.Numerics
	%struct.CompressedAssemblyDescriptor {
		i32 65872, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14550992; uint32_t buffer_offset
	}, ; 115: System.Runtime.Serialization.Formatters
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14616864; uint32_t buffer_offset
	}, ; 116: System.Runtime.Serialization.Json
	%struct.CompressedAssemblyDescriptor {
		i32 23336, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14632520; uint32_t buffer_offset
	}, ; 117: System.Runtime.Serialization.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14655856; uint32_t buffer_offset
	}, ; 118: System.Runtime.Serialization.Xml
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14672536; uint32_t buffer_offset
	}, ; 119: System.Runtime.Serialization
	%struct.CompressedAssemblyDescriptor {
		i32 44840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14689728; uint32_t buffer_offset
	}, ; 120: System.Runtime
	%struct.CompressedAssemblyDescriptor {
		i32 58152, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14734568; uint32_t buffer_offset
	}, ; 121: System.Security.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 55120, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14792720; uint32_t buffer_offset
	}, ; 122: System.Security.Claims
	%struct.CompressedAssemblyDescriptor {
		i32 17232, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14847840; uint32_t buffer_offset
	}, ; 123: System.Security.Cryptography.Algorithms
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14865072; uint32_t buffer_offset
	}, ; 124: System.Security.Cryptography.Cng
	%struct.CompressedAssemblyDescriptor {
		i32 16208, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14881240; uint32_t buffer_offset
	}, ; 125: System.Security.Cryptography.Csp
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14897448; uint32_t buffer_offset
	}, ; 126: System.Security.Cryptography.Encoding
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14913144; uint32_t buffer_offset
	}, ; 127: System.Security.Cryptography.OpenSsl
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14928800; uint32_t buffer_offset
	}, ; 128: System.Security.Cryptography.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14944456; uint32_t buffer_offset
	}, ; 129: System.Security.Cryptography.X509Certificates
	%struct.CompressedAssemblyDescriptor {
		i32 853288, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14961136; uint32_t buffer_offset
	}, ; 130: System.Security.Cryptography
	%struct.CompressedAssemblyDescriptor {
		i32 37672, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15814424; uint32_t buffer_offset
	}, ; 131: System.Security.Principal.Windows
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15852096; uint32_t buffer_offset
	}, ; 132: System.Security.Principal
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15867240; uint32_t buffer_offset
	}, ; 133: System.Security.SecureString
	%struct.CompressedAssemblyDescriptor {
		i32 18216, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15882936; uint32_t buffer_offset
	}, ; 134: System.Security
	%struct.CompressedAssemblyDescriptor {
		i32 16720, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15901152; uint32_t buffer_offset
	}, ; 135: System.ServiceModel.Web
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15917872; uint32_t buffer_offset
	}, ; 136: System.ServiceProcess
	%struct.CompressedAssemblyDescriptor {
		i32 742736, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15933568; uint32_t buffer_offset
	}, ; 137: System.Text.Encoding.CodePages
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16676304; uint32_t buffer_offset
	}, ; 138: System.Text.Encoding.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16691960; uint32_t buffer_offset
	}, ; 139: System.Text.Encoding
	%struct.CompressedAssemblyDescriptor {
		i32 65872, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16707656; uint32_t buffer_offset
	}, ; 140: System.Text.Encodings.Web
	%struct.CompressedAssemblyDescriptor {
		i32 649000, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16773528; uint32_t buffer_offset
	}, ; 141: System.Text.Json
	%struct.CompressedAssemblyDescriptor {
		i32 384848, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17422528; uint32_t buffer_offset
	}, ; 142: System.Text.RegularExpressions
	%struct.CompressedAssemblyDescriptor {
		i32 33576, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17807376; uint32_t buffer_offset
	}, ; 143: System.Threading.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 66344, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17840952; uint32_t buffer_offset
	}, ; 144: System.Threading.Channels
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17907296; uint32_t buffer_offset
	}, ; 145: System.Threading.Overlapped
	%struct.CompressedAssemblyDescriptor {
		i32 185640, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17922952; uint32_t buffer_offset
	}, ; 146: System.Threading.Tasks.Dataflow
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18108592; uint32_t buffer_offset
	}, ; 147: System.Threading.Tasks.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 61224, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18124288; uint32_t buffer_offset
	}, ; 148: System.Threading.Tasks.Parallel
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18185512; uint32_t buffer_offset
	}, ; 149: System.Threading.Tasks
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18202192; uint32_t buffer_offset
	}, ; 150: System.Threading.Thread
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18217848; uint32_t buffer_offset
	}, ; 151: System.Threading.ThreadPool
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18233504; uint32_t buffer_offset
	}, ; 152: System.Threading.Timer
	%struct.CompressedAssemblyDescriptor {
		i32 44840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18248648; uint32_t buffer_offset
	}, ; 153: System.Threading
	%struct.CompressedAssemblyDescriptor {
		i32 175952, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18293488; uint32_t buffer_offset
	}, ; 154: System.Transactions.Local
	%struct.CompressedAssemblyDescriptor {
		i32 16720, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18469440; uint32_t buffer_offset
	}, ; 155: System.Transactions
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18486160; uint32_t buffer_offset
	}, ; 156: System.ValueTuple
	%struct.CompressedAssemblyDescriptor {
		i32 30032, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18501856; uint32_t buffer_offset
	}, ; 157: System.Web.HttpUtility
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18531888; uint32_t buffer_offset
	}, ; 158: System.Web
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18547032; uint32_t buffer_offset
	}, ; 159: System.Windows
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18562688; uint32_t buffer_offset
	}, ; 160: System.Xml.Linq
	%struct.CompressedAssemblyDescriptor {
		i32 21800, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18578384; uint32_t buffer_offset
	}, ; 161: System.Xml.ReaderWriter
	%struct.CompressedAssemblyDescriptor {
		i32 16208, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18600184; uint32_t buffer_offset
	}, ; 162: System.Xml.Serialization
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18616392; uint32_t buffer_offset
	}, ; 163: System.Xml.XDocument
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18632048; uint32_t buffer_offset
	}, ; 164: System.Xml.XPath.XDocument
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18648216; uint32_t buffer_offset
	}, ; 165: System.Xml.XPath
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18663872; uint32_t buffer_offset
	}, ; 166: System.Xml.XmlDocument
	%struct.CompressedAssemblyDescriptor {
		i32 17744, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18679568; uint32_t buffer_offset
	}, ; 167: System.Xml.XmlSerializer
	%struct.CompressedAssemblyDescriptor {
		i32 23376, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18697312; uint32_t buffer_offset
	}, ; 168: System.Xml
	%struct.CompressedAssemblyDescriptor {
		i32 50472, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18720688; uint32_t buffer_offset
	}, ; 169: System
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18771160; uint32_t buffer_offset
	}, ; 170: WindowsBase
	%struct.CompressedAssemblyDescriptor {
		i32 59688, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18787328; uint32_t buffer_offset
	}, ; 171: mscorlib
	%struct.CompressedAssemblyDescriptor {
		i32 100648, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18847016; uint32_t buffer_offset
	}, ; 172: netstandard
	%struct.CompressedAssemblyDescriptor {
		i32 244536, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18947664; uint32_t buffer_offset
	}, ; 173: Java.Interop
	%struct.CompressedAssemblyDescriptor {
		i32 83256, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 19192200; uint32_t buffer_offset
	}, ; 174: Mono.Android.Export
	%struct.CompressedAssemblyDescriptor {
		i32 22328, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 19275456; uint32_t buffer_offset
	}, ; 175: Mono.Android.Runtime
	%struct.CompressedAssemblyDescriptor {
		i32 41570144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 19297784; uint32_t buffer_offset
	}, ; 176: Mono.Android
	%struct.CompressedAssemblyDescriptor {
		i32 56160, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 60867928; uint32_t buffer_offset
	}, ; 177: System.IO.Hashing
	%struct.CompressedAssemblyDescriptor {
		i32 5000528, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 60924088; uint32_t buffer_offset
	} ; 178: System.Private.CoreLib
], align 4

@uncompressed_assemblies_data_size = dso_local local_unnamed_addr constant i32 65924616, align 4

@uncompressed_assemblies_data_buffer = dso_local local_unnamed_addr global [65924616 x i8] zeroinitializer, align 1

; Metadata
!llvm.module.flags = !{!0, !1, !7, !8, !9, !10}
!0 = !{i32 1, !"wchar_size", i32 4}
!1 = !{i32 7, !"PIC Level", i32 2}
!llvm.ident = !{!2}
!2 = !{!".NET for Android remotes/origin/release/10.0.1xx @ db080b91dbe7947a69005a203ea98d9bb207ad04"}
!3 = !{!4, !4, i64 0}
!4 = !{!"any pointer", !5, i64 0}
!5 = !{!"omnipotent char", !6, i64 0}
!6 = !{!"Simple C++ TBAA"}
!7 = !{i32 1, !"branch-target-enforcement", i32 0}
!8 = !{i32 1, !"sign-return-address", i32 0}
!9 = !{i32 1, !"sign-return-address-all", i32 0}
!10 = !{i32 1, !"sign-return-address-with-bkey", i32 0}
