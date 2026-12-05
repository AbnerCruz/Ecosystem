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
		i32 231424, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 0; uint32_t buffer_offset
	}, ; 0: Institution.Android
	%struct.CompressedAssemblyDescriptor {
		i32 3584, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 231424; uint32_t buffer_offset
	}, ; 1: _Microsoft.Android.Resource.Designer
	%struct.CompressedAssemblyDescriptor {
		i32 311592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 235008; uint32_t buffer_offset
	}, ; 2: Microsoft.CSharp
	%struct.CompressedAssemblyDescriptor {
		i32 428880, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 546600; uint32_t buffer_offset
	}, ; 3: Microsoft.VisualBasic.Core
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 975480; uint32_t buffer_offset
	}, ; 4: Microsoft.VisualBasic
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 992672; uint32_t buffer_offset
	}, ; 5: Microsoft.Win32.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 33064, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1008368; uint32_t buffer_offset
	}, ; 6: Microsoft.Win32.Registry
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1041432; uint32_t buffer_offset
	}, ; 7: System.AppContext
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1056616; uint32_t buffer_offset
	}, ; 8: System.Buffers
	%struct.CompressedAssemblyDescriptor {
		i32 88872, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1071760; uint32_t buffer_offset
	}, ; 9: System.Collections.Concurrent
	%struct.CompressedAssemblyDescriptor {
		i32 251176, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1160632; uint32_t buffer_offset
	}, ; 10: System.Collections.Immutable
	%struct.CompressedAssemblyDescriptor {
		i32 47912, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1411808; uint32_t buffer_offset
	}, ; 11: System.Collections.NonGeneric
	%struct.CompressedAssemblyDescriptor {
		i32 47952, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1459720; uint32_t buffer_offset
	}, ; 12: System.Collections.Specialized
	%struct.CompressedAssemblyDescriptor {
		i32 112936, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1507672; uint32_t buffer_offset
	}, ; 13: System.Collections
	%struct.CompressedAssemblyDescriptor {
		i32 102736, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1620608; uint32_t buffer_offset
	}, ; 14: System.ComponentModel.Annotations
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1723344; uint32_t buffer_offset
	}, ; 15: System.ComponentModel.DataAnnotations
	%struct.CompressedAssemblyDescriptor {
		i32 26408, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1740024; uint32_t buffer_offset
	}, ; 16: System.ComponentModel.EventBasedAsync
	%struct.CompressedAssemblyDescriptor {
		i32 42280, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1766432; uint32_t buffer_offset
	}, ; 17: System.ComponentModel.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 316712, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1808712; uint32_t buffer_offset
	}, ; 18: System.ComponentModel.TypeConverter
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2125424; uint32_t buffer_offset
	}, ; 19: System.ComponentModel
	%struct.CompressedAssemblyDescriptor {
		i32 19240, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2141592; uint32_t buffer_offset
	}, ; 20: System.Configuration
	%struct.CompressedAssemblyDescriptor {
		i32 50472, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2160832; uint32_t buffer_offset
	}, ; 21: System.Console
	%struct.CompressedAssemblyDescriptor {
		i32 23376, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2211304; uint32_t buffer_offset
	}, ; 22: System.Core
	%struct.CompressedAssemblyDescriptor {
		i32 1018152, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2234680; uint32_t buffer_offset
	}, ; 23: System.Data.Common
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3252832; uint32_t buffer_offset
	}, ; 24: System.Data.DataSetExtensions
	%struct.CompressedAssemblyDescriptor {
		i32 25424, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3268488; uint32_t buffer_offset
	}, ; 25: System.Data
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3293912; uint32_t buffer_offset
	}, ; 26: System.Diagnostics.Contracts
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3310080; uint32_t buffer_offset
	}, ; 27: System.Diagnostics.Debug
	%struct.CompressedAssemblyDescriptor {
		i32 202576, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3325736; uint32_t buffer_offset
	}, ; 28: System.Diagnostics.DiagnosticSource
	%struct.CompressedAssemblyDescriptor {
		i32 29520, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3528312; uint32_t buffer_offset
	}, ; 29: System.Diagnostics.FileVersionInfo
	%struct.CompressedAssemblyDescriptor {
		i32 129360, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3557832; uint32_t buffer_offset
	}, ; 30: System.Diagnostics.Process
	%struct.CompressedAssemblyDescriptor {
		i32 25896, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3687192; uint32_t buffer_offset
	}, ; 31: System.Diagnostics.StackTrace
	%struct.CompressedAssemblyDescriptor {
		i32 31528, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3713088; uint32_t buffer_offset
	}, ; 32: System.Diagnostics.TextWriterTraceListener
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3744616; uint32_t buffer_offset
	}, ; 33: System.Diagnostics.Tools
	%struct.CompressedAssemblyDescriptor {
		i32 58664, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3759760; uint32_t buffer_offset
	}, ; 34: System.Diagnostics.TraceSource
	%struct.CompressedAssemblyDescriptor {
		i32 16208, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3818424; uint32_t buffer_offset
	}, ; 35: System.Diagnostics.Tracing
	%struct.CompressedAssemblyDescriptor {
		i32 64808, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3834632; uint32_t buffer_offset
	}, ; 36: System.Drawing.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 20264, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3899440; uint32_t buffer_offset
	}, ; 37: System.Drawing
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3919704; uint32_t buffer_offset
	}, ; 38: System.Dynamic.Runtime
	%struct.CompressedAssemblyDescriptor {
		i32 97104, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3935872; uint32_t buffer_offset
	}, ; 39: System.Formats.Asn1
	%struct.CompressedAssemblyDescriptor {
		i32 127312, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4032976; uint32_t buffer_offset
	}, ; 40: System.Formats.Tar
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4160288; uint32_t buffer_offset
	}, ; 41: System.Globalization.Calendars
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4175944; uint32_t buffer_offset
	}, ; 42: System.Globalization.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4191088; uint32_t buffer_offset
	}, ; 43: System.Globalization
	%struct.CompressedAssemblyDescriptor {
		i32 41256, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4206744; uint32_t buffer_offset
	}, ; 44: System.IO.Compression.Brotli
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4248000; uint32_t buffer_offset
	}, ; 45: System.IO.Compression.FileSystem
	%struct.CompressedAssemblyDescriptor {
		i32 53544, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4263144; uint32_t buffer_offset
	}, ; 46: System.IO.Compression.ZipFile
	%struct.CompressedAssemblyDescriptor {
		i32 167760, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4316688; uint32_t buffer_offset
	}, ; 47: System.IO.Compression
	%struct.CompressedAssemblyDescriptor {
		i32 32080, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4484448; uint32_t buffer_offset
	}, ; 48: System.IO.FileSystem.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 51496, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4516528; uint32_t buffer_offset
	}, ; 49: System.IO.FileSystem.DriveInfo
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4568024; uint32_t buffer_offset
	}, ; 50: System.IO.FileSystem.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 55120, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4583168; uint32_t buffer_offset
	}, ; 51: System.IO.FileSystem.Watcher
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4638288; uint32_t buffer_offset
	}, ; 52: System.IO.FileSystem
	%struct.CompressedAssemblyDescriptor {
		i32 43304, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4653984; uint32_t buffer_offset
	}, ; 53: System.IO.IsolatedStorage
	%struct.CompressedAssemblyDescriptor {
		i32 50000, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4697288; uint32_t buffer_offset
	}, ; 54: System.IO.MemoryMappedFiles
	%struct.CompressedAssemblyDescriptor {
		i32 78120, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4747288; uint32_t buffer_offset
	}, ; 55: System.IO.Pipelines
	%struct.CompressedAssemblyDescriptor {
		i32 23336, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4825408; uint32_t buffer_offset
	}, ; 56: System.IO.Pipes.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 67408, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4848744; uint32_t buffer_offset
	}, ; 57: System.IO.Pipes
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4916152; uint32_t buffer_offset
	}, ; 58: System.IO.UnmanagedMemoryStream
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4931808; uint32_t buffer_offset
	}, ; 59: System.IO
	%struct.CompressedAssemblyDescriptor {
		i32 456488, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4947464; uint32_t buffer_offset
	}, ; 60: System.Linq.AsyncEnumerable
	%struct.CompressedAssemblyDescriptor {
		i32 575272, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 5403952; uint32_t buffer_offset
	}, ; 61: System.Linq.Expressions
	%struct.CompressedAssemblyDescriptor {
		i32 223016, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 5979224; uint32_t buffer_offset
	}, ; 62: System.Linq.Parallel
	%struct.CompressedAssemblyDescriptor {
		i32 78672, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6202240; uint32_t buffer_offset
	}, ; 63: System.Linq.Queryable
	%struct.CompressedAssemblyDescriptor {
		i32 201000, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6280912; uint32_t buffer_offset
	}, ; 64: System.Linq
	%struct.CompressedAssemblyDescriptor {
		i32 55592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6481912; uint32_t buffer_offset
	}, ; 65: System.Memory
	%struct.CompressedAssemblyDescriptor {
		i32 56144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6537504; uint32_t buffer_offset
	}, ; 66: System.Net.Http.Json
	%struct.CompressedAssemblyDescriptor {
		i32 681256, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6593648; uint32_t buffer_offset
	}, ; 67: System.Net.Http
	%struct.CompressedAssemblyDescriptor {
		i32 132904, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7274904; uint32_t buffer_offset
	}, ; 68: System.Net.HttpListener
	%struct.CompressedAssemblyDescriptor {
		i32 175952, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7407808; uint32_t buffer_offset
	}, ; 69: System.Net.Mail
	%struct.CompressedAssemblyDescriptor {
		i32 52560, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7583760; uint32_t buffer_offset
	}, ; 70: System.Net.NameResolution
	%struct.CompressedAssemblyDescriptor {
		i32 66384, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7636320; uint32_t buffer_offset
	}, ; 71: System.Net.NetworkInformation
	%struct.CompressedAssemblyDescriptor {
		i32 55592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7702704; uint32_t buffer_offset
	}, ; 72: System.Net.Ping
	%struct.CompressedAssemblyDescriptor {
		i32 108840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7758296; uint32_t buffer_offset
	}, ; 73: System.Net.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 171816, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7867136; uint32_t buffer_offset
	}, ; 74: System.Net.Quic
	%struct.CompressedAssemblyDescriptor {
		i32 161576, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8038952; uint32_t buffer_offset
	}, ; 75: System.Net.Requests
	%struct.CompressedAssemblyDescriptor {
		i32 255784, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8200528; uint32_t buffer_offset
	}, ; 76: System.Net.Security
	%struct.CompressedAssemblyDescriptor {
		i32 40784, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8456312; uint32_t buffer_offset
	}, ; 77: System.Net.ServerSentEvents
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8497096; uint32_t buffer_offset
	}, ; 78: System.Net.ServicePoint
	%struct.CompressedAssemblyDescriptor {
		i32 238416, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8512240; uint32_t buffer_offset
	}, ; 79: System.Net.Sockets
	%struct.CompressedAssemblyDescriptor {
		i32 70440, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8750656; uint32_t buffer_offset
	}, ; 80: System.Net.WebClient
	%struct.CompressedAssemblyDescriptor {
		i32 33064, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8821096; uint32_t buffer_offset
	}, ; 81: System.Net.WebHeaderCollection
	%struct.CompressedAssemblyDescriptor {
		i32 23336, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8854160; uint32_t buffer_offset
	}, ; 82: System.Net.WebProxy
	%struct.CompressedAssemblyDescriptor {
		i32 51496, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8877496; uint32_t buffer_offset
	}, ; 83: System.Net.WebSockets.Client
	%struct.CompressedAssemblyDescriptor {
		i32 109352, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8928992; uint32_t buffer_offset
	}, ; 84: System.Net.WebSockets
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9038344; uint32_t buffer_offset
	}, ; 85: System.Net
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9055536; uint32_t buffer_offset
	}, ; 86: System.Numerics.Vectors
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9071232; uint32_t buffer_offset
	}, ; 87: System.Numerics
	%struct.CompressedAssemblyDescriptor {
		i32 41296, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9086376; uint32_t buffer_offset
	}, ; 88: System.ObjectModel
	%struct.CompressedAssemblyDescriptor {
		i32 859432, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9127672; uint32_t buffer_offset
	}, ; 89: System.Private.DataContractSerialization
	%struct.CompressedAssemblyDescriptor {
		i32 105768, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9987104; uint32_t buffer_offset
	}, ; 90: System.Private.Uri
	%struct.CompressedAssemblyDescriptor {
		i32 153896, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 10092872; uint32_t buffer_offset
	}, ; 91: System.Private.Xml.Linq
	%struct.CompressedAssemblyDescriptor {
		i32 3107152, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 10246768; uint32_t buffer_offset
	}, ; 92: System.Private.Xml
	%struct.CompressedAssemblyDescriptor {
		i32 38184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13353920; uint32_t buffer_offset
	}, ; 93: System.Reflection.DispatchProxy
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13392104; uint32_t buffer_offset
	}, ; 94: System.Reflection.Emit.ILGeneration
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13407760; uint32_t buffer_offset
	}, ; 95: System.Reflection.Emit.Lightweight
	%struct.CompressedAssemblyDescriptor {
		i32 133416, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13423416; uint32_t buffer_offset
	}, ; 96: System.Reflection.Emit
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13556832; uint32_t buffer_offset
	}, ; 97: System.Reflection.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 503592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13571976; uint32_t buffer_offset
	}, ; 98: System.Reflection.Metadata
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14075568; uint32_t buffer_offset
	}, ; 99: System.Reflection.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 24400, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14091224; uint32_t buffer_offset
	}, ; 100: System.Reflection.TypeExtensions
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14115624; uint32_t buffer_offset
	}, ; 101: System.Reflection
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14131792; uint32_t buffer_offset
	}, ; 102: System.Resources.Reader
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14146976; uint32_t buffer_offset
	}, ; 103: System.Resources.ResourceManager
	%struct.CompressedAssemblyDescriptor {
		i32 26920, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14162632; uint32_t buffer_offset
	}, ; 104: System.Resources.Writer
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14189552; uint32_t buffer_offset
	}, ; 105: System.Runtime.CompilerServices.Unsafe
	%struct.CompressedAssemblyDescriptor {
		i32 17232, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14204696; uint32_t buffer_offset
	}, ; 106: System.Runtime.CompilerServices.VisualC
	%struct.CompressedAssemblyDescriptor {
		i32 17704, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14221928; uint32_t buffer_offset
	}, ; 107: System.Runtime.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14239632; uint32_t buffer_offset
	}, ; 108: System.Runtime.Handles
	%struct.CompressedAssemblyDescriptor {
		i32 38184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14255288; uint32_t buffer_offset
	}, ; 109: System.Runtime.InteropServices.JavaScript
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14293472; uint32_t buffer_offset
	}, ; 110: System.Runtime.InteropServices.RuntimeInformation
	%struct.CompressedAssemblyDescriptor {
		i32 64848, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14309128; uint32_t buffer_offset
	}, ; 111: System.Runtime.InteropServices
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14373976; uint32_t buffer_offset
	}, ; 112: System.Runtime.Intrinsics
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14391168; uint32_t buffer_offset
	}, ; 113: System.Runtime.Loader
	%struct.CompressedAssemblyDescriptor {
		i32 145192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14406824; uint32_t buffer_offset
	}, ; 114: System.Runtime.Numerics
	%struct.CompressedAssemblyDescriptor {
		i32 65872, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14552016; uint32_t buffer_offset
	}, ; 115: System.Runtime.Serialization.Formatters
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14617888; uint32_t buffer_offset
	}, ; 116: System.Runtime.Serialization.Json
	%struct.CompressedAssemblyDescriptor {
		i32 23336, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14633544; uint32_t buffer_offset
	}, ; 117: System.Runtime.Serialization.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14656880; uint32_t buffer_offset
	}, ; 118: System.Runtime.Serialization.Xml
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14673560; uint32_t buffer_offset
	}, ; 119: System.Runtime.Serialization
	%struct.CompressedAssemblyDescriptor {
		i32 44840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14690752; uint32_t buffer_offset
	}, ; 120: System.Runtime
	%struct.CompressedAssemblyDescriptor {
		i32 58152, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14735592; uint32_t buffer_offset
	}, ; 121: System.Security.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 55120, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14793744; uint32_t buffer_offset
	}, ; 122: System.Security.Claims
	%struct.CompressedAssemblyDescriptor {
		i32 17232, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14848864; uint32_t buffer_offset
	}, ; 123: System.Security.Cryptography.Algorithms
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14866096; uint32_t buffer_offset
	}, ; 124: System.Security.Cryptography.Cng
	%struct.CompressedAssemblyDescriptor {
		i32 16208, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14882264; uint32_t buffer_offset
	}, ; 125: System.Security.Cryptography.Csp
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14898472; uint32_t buffer_offset
	}, ; 126: System.Security.Cryptography.Encoding
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14914168; uint32_t buffer_offset
	}, ; 127: System.Security.Cryptography.OpenSsl
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14929824; uint32_t buffer_offset
	}, ; 128: System.Security.Cryptography.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14945480; uint32_t buffer_offset
	}, ; 129: System.Security.Cryptography.X509Certificates
	%struct.CompressedAssemblyDescriptor {
		i32 853288, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14962160; uint32_t buffer_offset
	}, ; 130: System.Security.Cryptography
	%struct.CompressedAssemblyDescriptor {
		i32 37672, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15815448; uint32_t buffer_offset
	}, ; 131: System.Security.Principal.Windows
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15853120; uint32_t buffer_offset
	}, ; 132: System.Security.Principal
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15868264; uint32_t buffer_offset
	}, ; 133: System.Security.SecureString
	%struct.CompressedAssemblyDescriptor {
		i32 18216, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15883960; uint32_t buffer_offset
	}, ; 134: System.Security
	%struct.CompressedAssemblyDescriptor {
		i32 16720, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15902176; uint32_t buffer_offset
	}, ; 135: System.ServiceModel.Web
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15918896; uint32_t buffer_offset
	}, ; 136: System.ServiceProcess
	%struct.CompressedAssemblyDescriptor {
		i32 742736, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15934592; uint32_t buffer_offset
	}, ; 137: System.Text.Encoding.CodePages
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16677328; uint32_t buffer_offset
	}, ; 138: System.Text.Encoding.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16692984; uint32_t buffer_offset
	}, ; 139: System.Text.Encoding
	%struct.CompressedAssemblyDescriptor {
		i32 65872, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16708680; uint32_t buffer_offset
	}, ; 140: System.Text.Encodings.Web
	%struct.CompressedAssemblyDescriptor {
		i32 649000, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16774552; uint32_t buffer_offset
	}, ; 141: System.Text.Json
	%struct.CompressedAssemblyDescriptor {
		i32 384848, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17423552; uint32_t buffer_offset
	}, ; 142: System.Text.RegularExpressions
	%struct.CompressedAssemblyDescriptor {
		i32 33576, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17808400; uint32_t buffer_offset
	}, ; 143: System.Threading.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 66344, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17841976; uint32_t buffer_offset
	}, ; 144: System.Threading.Channels
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17908320; uint32_t buffer_offset
	}, ; 145: System.Threading.Overlapped
	%struct.CompressedAssemblyDescriptor {
		i32 185640, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17923976; uint32_t buffer_offset
	}, ; 146: System.Threading.Tasks.Dataflow
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18109616; uint32_t buffer_offset
	}, ; 147: System.Threading.Tasks.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 61224, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18125312; uint32_t buffer_offset
	}, ; 148: System.Threading.Tasks.Parallel
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18186536; uint32_t buffer_offset
	}, ; 149: System.Threading.Tasks
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18203216; uint32_t buffer_offset
	}, ; 150: System.Threading.Thread
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18218872; uint32_t buffer_offset
	}, ; 151: System.Threading.ThreadPool
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18234528; uint32_t buffer_offset
	}, ; 152: System.Threading.Timer
	%struct.CompressedAssemblyDescriptor {
		i32 44840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18249672; uint32_t buffer_offset
	}, ; 153: System.Threading
	%struct.CompressedAssemblyDescriptor {
		i32 175952, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18294512; uint32_t buffer_offset
	}, ; 154: System.Transactions.Local
	%struct.CompressedAssemblyDescriptor {
		i32 16720, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18470464; uint32_t buffer_offset
	}, ; 155: System.Transactions
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18487184; uint32_t buffer_offset
	}, ; 156: System.ValueTuple
	%struct.CompressedAssemblyDescriptor {
		i32 30032, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18502880; uint32_t buffer_offset
	}, ; 157: System.Web.HttpUtility
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18532912; uint32_t buffer_offset
	}, ; 158: System.Web
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18548056; uint32_t buffer_offset
	}, ; 159: System.Windows
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18563712; uint32_t buffer_offset
	}, ; 160: System.Xml.Linq
	%struct.CompressedAssemblyDescriptor {
		i32 21800, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18579408; uint32_t buffer_offset
	}, ; 161: System.Xml.ReaderWriter
	%struct.CompressedAssemblyDescriptor {
		i32 16208, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18601208; uint32_t buffer_offset
	}, ; 162: System.Xml.Serialization
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18617416; uint32_t buffer_offset
	}, ; 163: System.Xml.XDocument
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18633072; uint32_t buffer_offset
	}, ; 164: System.Xml.XPath.XDocument
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18649240; uint32_t buffer_offset
	}, ; 165: System.Xml.XPath
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18664896; uint32_t buffer_offset
	}, ; 166: System.Xml.XmlDocument
	%struct.CompressedAssemblyDescriptor {
		i32 17744, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18680592; uint32_t buffer_offset
	}, ; 167: System.Xml.XmlSerializer
	%struct.CompressedAssemblyDescriptor {
		i32 23376, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18698336; uint32_t buffer_offset
	}, ; 168: System.Xml
	%struct.CompressedAssemblyDescriptor {
		i32 50472, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18721712; uint32_t buffer_offset
	}, ; 169: System
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18772184; uint32_t buffer_offset
	}, ; 170: WindowsBase
	%struct.CompressedAssemblyDescriptor {
		i32 59688, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18788352; uint32_t buffer_offset
	}, ; 171: mscorlib
	%struct.CompressedAssemblyDescriptor {
		i32 100648, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18848040; uint32_t buffer_offset
	}, ; 172: netstandard
	%struct.CompressedAssemblyDescriptor {
		i32 244536, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18948688; uint32_t buffer_offset
	}, ; 173: Java.Interop
	%struct.CompressedAssemblyDescriptor {
		i32 83256, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 19193224; uint32_t buffer_offset
	}, ; 174: Mono.Android.Export
	%struct.CompressedAssemblyDescriptor {
		i32 22328, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 19276480; uint32_t buffer_offset
	}, ; 175: Mono.Android.Runtime
	%struct.CompressedAssemblyDescriptor {
		i32 41570144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 19298808; uint32_t buffer_offset
	}, ; 176: Mono.Android
	%struct.CompressedAssemblyDescriptor {
		i32 56160, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 60868952; uint32_t buffer_offset
	}, ; 177: System.IO.Hashing
	%struct.CompressedAssemblyDescriptor {
		i32 5000528, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 60925112; uint32_t buffer_offset
	} ; 178: System.Private.CoreLib
], align 4

@uncompressed_assemblies_data_size = dso_local local_unnamed_addr constant i32 65925640, align 4

@uncompressed_assemblies_data_buffer = dso_local local_unnamed_addr global [65925640 x i8] zeroinitializer, align 1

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
