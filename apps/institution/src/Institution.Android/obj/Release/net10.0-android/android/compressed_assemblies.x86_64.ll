; ModuleID = 'compressed_assemblies.x86_64.ll'
source_filename = "compressed_assemblies.x86_64.ll"
target datalayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-f80:128-n8:16:32:64-S128"
target triple = "x86_64-unknown-linux-android21"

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
		i32 311632, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 235008; uint32_t buffer_offset
	}, ; 2: Microsoft.CSharp
	%struct.CompressedAssemblyDescriptor {
		i32 428840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 546640; uint32_t buffer_offset
	}, ; 3: Microsoft.VisualBasic.Core
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 975480; uint32_t buffer_offset
	}, ; 4: Microsoft.VisualBasic
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 992672; uint32_t buffer_offset
	}, ; 5: Microsoft.Win32.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 33104, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1008328; uint32_t buffer_offset
	}, ; 6: Microsoft.Win32.Registry
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1041432; uint32_t buffer_offset
	}, ; 7: System.AppContext
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1056576; uint32_t buffer_offset
	}, ; 8: System.Buffers
	%struct.CompressedAssemblyDescriptor {
		i32 88872, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1071720; uint32_t buffer_offset
	}, ; 9: System.Collections.Concurrent
	%struct.CompressedAssemblyDescriptor {
		i32 251176, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1160592; uint32_t buffer_offset
	}, ; 10: System.Collections.Immutable
	%struct.CompressedAssemblyDescriptor {
		i32 47912, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1411768; uint32_t buffer_offset
	}, ; 11: System.Collections.NonGeneric
	%struct.CompressedAssemblyDescriptor {
		i32 47912, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1459680; uint32_t buffer_offset
	}, ; 12: System.Collections.Specialized
	%struct.CompressedAssemblyDescriptor {
		i32 112936, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1507592; uint32_t buffer_offset
	}, ; 13: System.Collections
	%struct.CompressedAssemblyDescriptor {
		i32 102696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1620528; uint32_t buffer_offset
	}, ; 14: System.ComponentModel.Annotations
	%struct.CompressedAssemblyDescriptor {
		i32 16720, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1723224; uint32_t buffer_offset
	}, ; 15: System.ComponentModel.DataAnnotations
	%struct.CompressedAssemblyDescriptor {
		i32 26408, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1739944; uint32_t buffer_offset
	}, ; 16: System.ComponentModel.EventBasedAsync
	%struct.CompressedAssemblyDescriptor {
		i32 42320, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1766352; uint32_t buffer_offset
	}, ; 17: System.ComponentModel.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 316752, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 1808672; uint32_t buffer_offset
	}, ; 18: System.ComponentModel.TypeConverter
	%struct.CompressedAssemblyDescriptor {
		i32 16208, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2125424; uint32_t buffer_offset
	}, ; 19: System.ComponentModel
	%struct.CompressedAssemblyDescriptor {
		i32 19240, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2141632; uint32_t buffer_offset
	}, ; 20: System.Configuration
	%struct.CompressedAssemblyDescriptor {
		i32 50472, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2160872; uint32_t buffer_offset
	}, ; 21: System.Console
	%struct.CompressedAssemblyDescriptor {
		i32 23376, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2211344; uint32_t buffer_offset
	}, ; 22: System.Core
	%struct.CompressedAssemblyDescriptor {
		i32 1018192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 2234720; uint32_t buffer_offset
	}, ; 23: System.Data.Common
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3252912; uint32_t buffer_offset
	}, ; 24: System.Data.DataSetExtensions
	%struct.CompressedAssemblyDescriptor {
		i32 25384, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3268568; uint32_t buffer_offset
	}, ; 25: System.Data
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3293952; uint32_t buffer_offset
	}, ; 26: System.Diagnostics.Contracts
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3310120; uint32_t buffer_offset
	}, ; 27: System.Diagnostics.Debug
	%struct.CompressedAssemblyDescriptor {
		i32 202536, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3325776; uint32_t buffer_offset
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
		i32 25936, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3687192; uint32_t buffer_offset
	}, ; 31: System.Diagnostics.StackTrace
	%struct.CompressedAssemblyDescriptor {
		i32 31528, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3713128; uint32_t buffer_offset
	}, ; 32: System.Diagnostics.TextWriterTraceListener
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3744656; uint32_t buffer_offset
	}, ; 33: System.Diagnostics.Tools
	%struct.CompressedAssemblyDescriptor {
		i32 58704, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3759800; uint32_t buffer_offset
	}, ; 34: System.Diagnostics.TraceSource
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3818504; uint32_t buffer_offset
	}, ; 35: System.Diagnostics.Tracing
	%struct.CompressedAssemblyDescriptor {
		i32 64808, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3834672; uint32_t buffer_offset
	}, ; 36: System.Drawing.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 20264, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3899480; uint32_t buffer_offset
	}, ; 37: System.Drawing
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3919744; uint32_t buffer_offset
	}, ; 38: System.Dynamic.Runtime
	%struct.CompressedAssemblyDescriptor {
		i32 97104, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 3935912; uint32_t buffer_offset
	}, ; 39: System.Formats.Asn1
	%struct.CompressedAssemblyDescriptor {
		i32 127272, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4033016; uint32_t buffer_offset
	}, ; 40: System.Formats.Tar
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4160288; uint32_t buffer_offset
	}, ; 41: System.Globalization.Calendars
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4175944; uint32_t buffer_offset
	}, ; 42: System.Globalization.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4191128; uint32_t buffer_offset
	}, ; 43: System.Globalization
	%struct.CompressedAssemblyDescriptor {
		i32 41256, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4206784; uint32_t buffer_offset
	}, ; 44: System.IO.Compression.Brotli
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4248040; uint32_t buffer_offset
	}, ; 45: System.IO.Compression.FileSystem
	%struct.CompressedAssemblyDescriptor {
		i32 53544, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4263224; uint32_t buffer_offset
	}, ; 46: System.IO.Compression.ZipFile
	%struct.CompressedAssemblyDescriptor {
		i32 167720, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4316768; uint32_t buffer_offset
	}, ; 47: System.IO.Compression
	%struct.CompressedAssemblyDescriptor {
		i32 32080, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4484488; uint32_t buffer_offset
	}, ; 48: System.IO.FileSystem.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 51536, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4516568; uint32_t buffer_offset
	}, ; 49: System.IO.FileSystem.DriveInfo
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4568104; uint32_t buffer_offset
	}, ; 50: System.IO.FileSystem.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 55080, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4583248; uint32_t buffer_offset
	}, ; 51: System.IO.FileSystem.Watcher
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4638328; uint32_t buffer_offset
	}, ; 52: System.IO.FileSystem
	%struct.CompressedAssemblyDescriptor {
		i32 43304, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4653984; uint32_t buffer_offset
	}, ; 53: System.IO.IsolatedStorage
	%struct.CompressedAssemblyDescriptor {
		i32 49960, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4697288; uint32_t buffer_offset
	}, ; 54: System.IO.MemoryMappedFiles
	%struct.CompressedAssemblyDescriptor {
		i32 78160, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4747248; uint32_t buffer_offset
	}, ; 55: System.IO.Pipelines
	%struct.CompressedAssemblyDescriptor {
		i32 23376, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4825408; uint32_t buffer_offset
	}, ; 56: System.IO.Pipes.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 67368, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4848784; uint32_t buffer_offset
	}, ; 57: System.IO.Pipes
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4916152; uint32_t buffer_offset
	}, ; 58: System.IO.UnmanagedMemoryStream
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4931848; uint32_t buffer_offset
	}, ; 59: System.IO
	%struct.CompressedAssemblyDescriptor {
		i32 456528, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 4947504; uint32_t buffer_offset
	}, ; 60: System.Linq.AsyncEnumerable
	%struct.CompressedAssemblyDescriptor {
		i32 575312, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 5404032; uint32_t buffer_offset
	}, ; 61: System.Linq.Expressions
	%struct.CompressedAssemblyDescriptor {
		i32 223056, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 5979344; uint32_t buffer_offset
	}, ; 62: System.Linq.Parallel
	%struct.CompressedAssemblyDescriptor {
		i32 78632, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6202400; uint32_t buffer_offset
	}, ; 63: System.Linq.Queryable
	%struct.CompressedAssemblyDescriptor {
		i32 201000, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6281032; uint32_t buffer_offset
	}, ; 64: System.Linq
	%struct.CompressedAssemblyDescriptor {
		i32 55592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6482032; uint32_t buffer_offset
	}, ; 65: System.Memory
	%struct.CompressedAssemblyDescriptor {
		i32 56104, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6537624; uint32_t buffer_offset
	}, ; 66: System.Net.Http.Json
	%struct.CompressedAssemblyDescriptor {
		i32 681256, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 6593728; uint32_t buffer_offset
	}, ; 67: System.Net.Http
	%struct.CompressedAssemblyDescriptor {
		i32 132904, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7274984; uint32_t buffer_offset
	}, ; 68: System.Net.HttpListener
	%struct.CompressedAssemblyDescriptor {
		i32 175912, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7407888; uint32_t buffer_offset
	}, ; 69: System.Net.Mail
	%struct.CompressedAssemblyDescriptor {
		i32 52520, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7583800; uint32_t buffer_offset
	}, ; 70: System.Net.NameResolution
	%struct.CompressedAssemblyDescriptor {
		i32 66384, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7636320; uint32_t buffer_offset
	}, ; 71: System.Net.NetworkInformation
	%struct.CompressedAssemblyDescriptor {
		i32 55632, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7702704; uint32_t buffer_offset
	}, ; 72: System.Net.Ping
	%struct.CompressedAssemblyDescriptor {
		i32 108840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7758336; uint32_t buffer_offset
	}, ; 73: System.Net.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 171856, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 7867176; uint32_t buffer_offset
	}, ; 74: System.Net.Quic
	%struct.CompressedAssemblyDescriptor {
		i32 161616, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8039032; uint32_t buffer_offset
	}, ; 75: System.Net.Requests
	%struct.CompressedAssemblyDescriptor {
		i32 255784, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8200648; uint32_t buffer_offset
	}, ; 76: System.Net.Security
	%struct.CompressedAssemblyDescriptor {
		i32 40784, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8456432; uint32_t buffer_offset
	}, ; 77: System.Net.ServerSentEvents
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8497216; uint32_t buffer_offset
	}, ; 78: System.Net.ServicePoint
	%struct.CompressedAssemblyDescriptor {
		i32 238376, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8512400; uint32_t buffer_offset
	}, ; 79: System.Net.Sockets
	%struct.CompressedAssemblyDescriptor {
		i32 70440, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8750776; uint32_t buffer_offset
	}, ; 80: System.Net.WebClient
	%struct.CompressedAssemblyDescriptor {
		i32 33064, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8821216; uint32_t buffer_offset
	}, ; 81: System.Net.WebHeaderCollection
	%struct.CompressedAssemblyDescriptor {
		i32 23376, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8854280; uint32_t buffer_offset
	}, ; 82: System.Net.WebProxy
	%struct.CompressedAssemblyDescriptor {
		i32 51496, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8877656; uint32_t buffer_offset
	}, ; 83: System.Net.WebSockets.Client
	%struct.CompressedAssemblyDescriptor {
		i32 109352, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 8929152; uint32_t buffer_offset
	}, ; 84: System.Net.WebSockets
	%struct.CompressedAssemblyDescriptor {
		i32 17232, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9038504; uint32_t buffer_offset
	}, ; 85: System.Net
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9055736; uint32_t buffer_offset
	}, ; 86: System.Numerics.Vectors
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9071392; uint32_t buffer_offset
	}, ; 87: System.Numerics
	%struct.CompressedAssemblyDescriptor {
		i32 41296, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9086536; uint32_t buffer_offset
	}, ; 88: System.ObjectModel
	%struct.CompressedAssemblyDescriptor {
		i32 859472, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9127832; uint32_t buffer_offset
	}, ; 89: System.Private.DataContractSerialization
	%struct.CompressedAssemblyDescriptor {
		i32 105768, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 9987304; uint32_t buffer_offset
	}, ; 90: System.Private.Uri
	%struct.CompressedAssemblyDescriptor {
		i32 153896, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 10093072; uint32_t buffer_offset
	}, ; 91: System.Private.Xml.Linq
	%struct.CompressedAssemblyDescriptor {
		i32 3107112, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 10246968; uint32_t buffer_offset
	}, ; 92: System.Private.Xml
	%struct.CompressedAssemblyDescriptor {
		i32 38184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13354080; uint32_t buffer_offset
	}, ; 93: System.Reflection.DispatchProxy
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13392264; uint32_t buffer_offset
	}, ; 94: System.Reflection.Emit.ILGeneration
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13407920; uint32_t buffer_offset
	}, ; 95: System.Reflection.Emit.Lightweight
	%struct.CompressedAssemblyDescriptor {
		i32 133416, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13423576; uint32_t buffer_offset
	}, ; 96: System.Reflection.Emit
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13556992; uint32_t buffer_offset
	}, ; 97: System.Reflection.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 503592, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 13572176; uint32_t buffer_offset
	}, ; 98: System.Reflection.Metadata
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14075768; uint32_t buffer_offset
	}, ; 99: System.Reflection.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 24360, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14091464; uint32_t buffer_offset
	}, ; 100: System.Reflection.TypeExtensions
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14115824; uint32_t buffer_offset
	}, ; 101: System.Reflection
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14131992; uint32_t buffer_offset
	}, ; 102: System.Resources.Reader
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14147176; uint32_t buffer_offset
	}, ; 103: System.Resources.ResourceManager
	%struct.CompressedAssemblyDescriptor {
		i32 26960, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14162832; uint32_t buffer_offset
	}, ; 104: System.Resources.Writer
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14189792; uint32_t buffer_offset
	}, ; 105: System.Runtime.CompilerServices.Unsafe
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14204936; uint32_t buffer_offset
	}, ; 106: System.Runtime.CompilerServices.VisualC
	%struct.CompressedAssemblyDescriptor {
		i32 17704, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14222128; uint32_t buffer_offset
	}, ; 107: System.Runtime.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14239832; uint32_t buffer_offset
	}, ; 108: System.Runtime.Handles
	%struct.CompressedAssemblyDescriptor {
		i32 38184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14255528; uint32_t buffer_offset
	}, ; 109: System.Runtime.InteropServices.JavaScript
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14293712; uint32_t buffer_offset
	}, ; 110: System.Runtime.InteropServices.RuntimeInformation
	%struct.CompressedAssemblyDescriptor {
		i32 64848, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14309368; uint32_t buffer_offset
	}, ; 111: System.Runtime.InteropServices
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14374216; uint32_t buffer_offset
	}, ; 112: System.Runtime.Intrinsics
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14391408; uint32_t buffer_offset
	}, ; 113: System.Runtime.Loader
	%struct.CompressedAssemblyDescriptor {
		i32 145192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14407104; uint32_t buffer_offset
	}, ; 114: System.Runtime.Numerics
	%struct.CompressedAssemblyDescriptor {
		i32 65832, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14552296; uint32_t buffer_offset
	}, ; 115: System.Runtime.Serialization.Formatters
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14618128; uint32_t buffer_offset
	}, ; 116: System.Runtime.Serialization.Json
	%struct.CompressedAssemblyDescriptor {
		i32 23336, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14633784; uint32_t buffer_offset
	}, ; 117: System.Runtime.Serialization.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14657120; uint32_t buffer_offset
	}, ; 118: System.Runtime.Serialization.Xml
	%struct.CompressedAssemblyDescriptor {
		i32 17192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14673800; uint32_t buffer_offset
	}, ; 119: System.Runtime.Serialization
	%struct.CompressedAssemblyDescriptor {
		i32 44840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14690992; uint32_t buffer_offset
	}, ; 120: System.Runtime
	%struct.CompressedAssemblyDescriptor {
		i32 58192, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14735832; uint32_t buffer_offset
	}, ; 121: System.Security.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 55120, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14794024; uint32_t buffer_offset
	}, ; 122: System.Security.Claims
	%struct.CompressedAssemblyDescriptor {
		i32 17232, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14849144; uint32_t buffer_offset
	}, ; 123: System.Security.Cryptography.Algorithms
	%struct.CompressedAssemblyDescriptor {
		i32 16208, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14866376; uint32_t buffer_offset
	}, ; 124: System.Security.Cryptography.Cng
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14882584; uint32_t buffer_offset
	}, ; 125: System.Security.Cryptography.Csp
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14898752; uint32_t buffer_offset
	}, ; 126: System.Security.Cryptography.Encoding
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14914408; uint32_t buffer_offset
	}, ; 127: System.Security.Cryptography.OpenSsl
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14930064; uint32_t buffer_offset
	}, ; 128: System.Security.Cryptography.Primitives
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14945720; uint32_t buffer_offset
	}, ; 129: System.Security.Cryptography.X509Certificates
	%struct.CompressedAssemblyDescriptor {
		i32 853328, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 14962400; uint32_t buffer_offset
	}, ; 130: System.Security.Cryptography
	%struct.CompressedAssemblyDescriptor {
		i32 37672, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15815728; uint32_t buffer_offset
	}, ; 131: System.Security.Principal.Windows
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15853400; uint32_t buffer_offset
	}, ; 132: System.Security.Principal
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15868544; uint32_t buffer_offset
	}, ; 133: System.Security.SecureString
	%struct.CompressedAssemblyDescriptor {
		i32 18216, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15884200; uint32_t buffer_offset
	}, ; 134: System.Security
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15902416; uint32_t buffer_offset
	}, ; 135: System.ServiceModel.Web
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15919096; uint32_t buffer_offset
	}, ; 136: System.ServiceProcess
	%struct.CompressedAssemblyDescriptor {
		i32 742736, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 15934752; uint32_t buffer_offset
	}, ; 137: System.Text.Encoding.CodePages
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16677488; uint32_t buffer_offset
	}, ; 138: System.Text.Encoding.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16693184; uint32_t buffer_offset
	}, ; 139: System.Text.Encoding
	%struct.CompressedAssemblyDescriptor {
		i32 65832, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16708880; uint32_t buffer_offset
	}, ; 140: System.Text.Encodings.Web
	%struct.CompressedAssemblyDescriptor {
		i32 649000, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 16774712; uint32_t buffer_offset
	}, ; 141: System.Text.Json
	%struct.CompressedAssemblyDescriptor {
		i32 384848, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17423712; uint32_t buffer_offset
	}, ; 142: System.Text.RegularExpressions
	%struct.CompressedAssemblyDescriptor {
		i32 33616, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17808560; uint32_t buffer_offset
	}, ; 143: System.Threading.AccessControl
	%struct.CompressedAssemblyDescriptor {
		i32 66344, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17842176; uint32_t buffer_offset
	}, ; 144: System.Threading.Channels
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17908520; uint32_t buffer_offset
	}, ; 145: System.Threading.Overlapped
	%struct.CompressedAssemblyDescriptor {
		i32 185640, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 17924176; uint32_t buffer_offset
	}, ; 146: System.Threading.Tasks.Dataflow
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18109816; uint32_t buffer_offset
	}, ; 147: System.Threading.Tasks.Extensions
	%struct.CompressedAssemblyDescriptor {
		i32 61224, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18125512; uint32_t buffer_offset
	}, ; 148: System.Threading.Tasks.Parallel
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18186736; uint32_t buffer_offset
	}, ; 149: System.Threading.Tasks
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18203416; uint32_t buffer_offset
	}, ; 150: System.Threading.Thread
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18219072; uint32_t buffer_offset
	}, ; 151: System.Threading.ThreadPool
	%struct.CompressedAssemblyDescriptor {
		i32 15184, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18234728; uint32_t buffer_offset
	}, ; 152: System.Threading.Timer
	%struct.CompressedAssemblyDescriptor {
		i32 44840, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18249912; uint32_t buffer_offset
	}, ; 153: System.Threading
	%struct.CompressedAssemblyDescriptor {
		i32 175952, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18294752; uint32_t buffer_offset
	}, ; 154: System.Transactions.Local
	%struct.CompressedAssemblyDescriptor {
		i32 16680, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18470704; uint32_t buffer_offset
	}, ; 155: System.Transactions
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18487384; uint32_t buffer_offset
	}, ; 156: System.ValueTuple
	%struct.CompressedAssemblyDescriptor {
		i32 30032, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18503080; uint32_t buffer_offset
	}, ; 157: System.Web.HttpUtility
	%struct.CompressedAssemblyDescriptor {
		i32 15144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18533112; uint32_t buffer_offset
	}, ; 158: System.Web
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18548256; uint32_t buffer_offset
	}, ; 159: System.Windows
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18563952; uint32_t buffer_offset
	}, ; 160: System.Xml.Linq
	%struct.CompressedAssemblyDescriptor {
		i32 21800, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18579608; uint32_t buffer_offset
	}, ; 161: System.Xml.ReaderWriter
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18601408; uint32_t buffer_offset
	}, ; 162: System.Xml.Serialization
	%struct.CompressedAssemblyDescriptor {
		i32 15696, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18617576; uint32_t buffer_offset
	}, ; 163: System.Xml.XDocument
	%struct.CompressedAssemblyDescriptor {
		i32 16168, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18633272; uint32_t buffer_offset
	}, ; 164: System.Xml.XPath.XDocument
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18649440; uint32_t buffer_offset
	}, ; 165: System.Xml.XPath
	%struct.CompressedAssemblyDescriptor {
		i32 15656, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18665096; uint32_t buffer_offset
	}, ; 166: System.Xml.XmlDocument
	%struct.CompressedAssemblyDescriptor {
		i32 17704, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18680752; uint32_t buffer_offset
	}, ; 167: System.Xml.XmlSerializer
	%struct.CompressedAssemblyDescriptor {
		i32 23336, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18698456; uint32_t buffer_offset
	}, ; 168: System.Xml
	%struct.CompressedAssemblyDescriptor {
		i32 50512, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18721792; uint32_t buffer_offset
	}, ; 169: System
	%struct.CompressedAssemblyDescriptor {
		i32 16208, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18772304; uint32_t buffer_offset
	}, ; 170: WindowsBase
	%struct.CompressedAssemblyDescriptor {
		i32 59688, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18788512; uint32_t buffer_offset
	}, ; 171: mscorlib
	%struct.CompressedAssemblyDescriptor {
		i32 100648, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18848200; uint32_t buffer_offset
	}, ; 172: netstandard
	%struct.CompressedAssemblyDescriptor {
		i32 244536, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 18948848; uint32_t buffer_offset
	}, ; 173: Java.Interop
	%struct.CompressedAssemblyDescriptor {
		i32 83256, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 19193384; uint32_t buffer_offset
	}, ; 174: Mono.Android.Export
	%struct.CompressedAssemblyDescriptor {
		i32 22328, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 19276640; uint32_t buffer_offset
	}, ; 175: Mono.Android.Runtime
	%struct.CompressedAssemblyDescriptor {
		i32 41570144, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 19298968; uint32_t buffer_offset
	}, ; 176: Mono.Android
	%struct.CompressedAssemblyDescriptor {
		i32 56160, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 60869112; uint32_t buffer_offset
	}, ; 177: System.IO.Hashing
	%struct.CompressedAssemblyDescriptor {
		i32 4965160, ; uint32_t uncompressed_file_size
		i1 false, ; bool loaded
		i32 60925272; uint32_t buffer_offset
	} ; 178: System.Private.CoreLib
], align 16

@uncompressed_assemblies_data_size = dso_local local_unnamed_addr constant i32 65890432, align 4

@uncompressed_assemblies_data_buffer = dso_local local_unnamed_addr global [65890432 x i8] zeroinitializer, align 16

; Metadata
!llvm.module.flags = !{!0, !1}
!0 = !{i32 1, !"wchar_size", i32 4}
!1 = !{i32 7, !"PIC Level", i32 2}
!llvm.ident = !{!2}
!2 = !{!".NET for Android remotes/origin/release/10.0.1xx @ db080b91dbe7947a69005a203ea98d9bb207ad04"}
!3 = !{!4, !4, i64 0}
!4 = !{!"any pointer", !5, i64 0}
!5 = !{!"omnipotent char", !6, i64 0}
!6 = !{!"Simple C++ TBAA"}
